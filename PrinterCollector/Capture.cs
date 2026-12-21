using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace PrinterCollector;

record RestoreEntry(string Printer, string OriginalPort, string CapturePort);

// In mẫu: đổi máy in sang cổng file tạm, in bằng SumatraPDF, lấy file .prn, trả lại cổng cũ.
static class CaptureService
{
    public const string CaptureDir = @"C:\PrnCapture";
    // Mỗi máy in một file khôi phục riêng (để chạy song song không ghi đè lẫn nhau).
    static string RestoreFile(string printer) => Path.Combine(CaptureDir, "_restore_" + SafeName(printer) + ".json");

    public static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    public static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    // Chạy một đoạn PowerShell, lỗi trả về trong Err (exit code 1).
    public static async Task<(int Exit, string Out, string Err)> RunPsAsync(string script, CancellationToken ct = default)
    {
        var full = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; "
                 + "try { " + script + " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
        var psi = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(full)) },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được powershell.exe");
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw;
        }
        return (p.ExitCode, (await o).Trim().TrimStart('\uFEFF'), (await e).Trim());
    }

    // ---- Trạng thái để khôi phục cổng cũ ----

    // Đọc mọi file _restore_*.json còn sót lại.
    public static List<RestoreEntry> LoadRestore()
    {
        var list = new List<RestoreEntry>();
        if (!Directory.Exists(CaptureDir)) return list;
        foreach (var f in Directory.GetFiles(CaptureDir, "_restore_*.json"))
        {
            try
            {
                var e = JsonSerializer.Deserialize<RestoreEntry>(File.ReadAllText(f));
                if (e != null) list.Add(e);
            }
            catch { }
        }
        return list;
    }

    static void SaveRestore(RestoreEntry e)
    {
        Directory.CreateDirectory(CaptureDir);
        File.WriteAllText(RestoreFile(e.Printer), JsonSerializer.Serialize(e));
    }

    static void DeleteRestore(string printer)
    {
        var f = RestoreFile(printer);
        if (File.Exists(f)) File.Delete(f);
    }

    // Đổi máy in sang cổng file. Trả về đường dẫn file cổng. Máy in đã dùng cổng file thì giữ nguyên.
    public static async Task<string> SwitchToCaptureAsync(PrinterInfo pr, CancellationToken ct)
    {
        Directory.CreateDirectory(CaptureDir);
        if (PrinterService.IsFilePort(pr.PortName)) return pr.PortName;

        var capture = Path.Combine(CaptureDir, SafeName(pr.Name) + ".prn");
        SaveRestore(new RestoreEntry(pr.Name, pr.PortName, capture)); // ghi trước khi đổi

        var r = await RunPsAsync(
            $"if (-not (Get-PrinterPort -Name {Q(capture)} -ErrorAction SilentlyContinue)) {{ Add-PrinterPort -Name {Q(capture)} }}; " +
            $"Set-Printer -Name {Q(pr.Name)} -PortName {Q(capture)}", ct);
        if (r.Exit != 0)
        {
            // đổi không thành công: máy in vẫn ở cổng cũ, bỏ mục khôi phục
            DeleteRestore(pr.Name);
            throw new InvalidOperationException(r.Err);
        }
        return capture;
    }

    // Trả máy in về cổng cũ, xoá cổng tạm. Không huỷ được giữa chừng.
    public static async Task RestoreAsync(string printer)
    {
        var e = LoadRestore().FirstOrDefault(x => x.Printer == printer);
        if (e == null) return;
        var r = await RunPsAsync(
            $"Set-Printer -Name {Q(e.Printer)} -PortName {Q(e.OriginalPort)}; " +
            $"Remove-PrinterPort -Name {Q(e.CapturePort)} -ErrorAction SilentlyContinue");
        if (r.Exit != 0) throw new InvalidOperationException(r.Err);
        DeleteRestore(printer);
        try { if (File.Exists(e.CapturePort)) File.Delete(e.CapturePort); } catch { }
    }

    // ---- In một file PDF ----

    // In pdf vào máy in (đang ở cổng file `capturePath`), rồi chuyển file nhận được thành `dest`. Trả về dung lượng file.
    public static async Task<long> PrintToFileAsync(string sumatraExe, string printer, string pdf, string capturePath, string dest, CancellationToken ct)
    {
        if (File.Exists(capturePath)) File.Delete(capturePath);

        var psi = new ProcessStartInfo(sumatraExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "-print-to", printer, "-silent", pdf },
        };
        using (var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được SumatraPDF"))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(120));
            try
            {
                await p.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                if (ct.IsCancellationRequested) throw;
                throw new TimeoutException("SumatraPDF không thoát sau 120 giây");
            }
            if (p.ExitCode != 0) throw new InvalidOperationException($"SumatraPDF trả về mã lỗi {p.ExitCode}");
        }

        if (!await WaitForCaptureAsync(printer, capturePath, ct))
            throw new TimeoutException("Quá 120 giây vẫn chưa nhận được dữ liệu in");

        File.Move(capturePath, dest, true);
        return new FileInfo(dest).Length;
    }

    // Đợi hàng đợi in của máy in trống và file cổng có dữ liệu, dung lượng không đổi 2 lần liên tiếp.
    static async Task<bool> WaitForCaptureAsync(string printer, string file, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        long last = -1;
        int stable = 0;
        await Task.Delay(1000, ct);
        while (sw.Elapsed.TotalSeconds < 120)
        {
            var r = await RunPsAsync($"@(Get-PrintJob -PrinterName {Q(printer)}).Count", ct);
            bool queueEmpty = r.Exit == 0 && r.Out == "0";
            long size = File.Exists(file) ? new FileInfo(file).Length : -1;
            if (queueEmpty && size > 0 && size == last)
            {
                if (++stable >= 2) return true;
            }
            else
            {
                stable = 0;
            }
            last = size;
            await Task.Delay(500, ct);
        }
        return false;
    }
}
