namespace PrinterCollector;

// Cài một máy in từ file inf: driver, cổng file riêng, rồi tạo máy in.
static class InstallService
{
    static string Q(string s) => CaptureService.Q(s);

    // Cổng file dành riêng cho máy in này: C:\PrnCapture\<tên model>.prn
    public static string PortPath(string model) =>
        Path.Combine(CaptureService.CaptureDir, CaptureService.SafeName(model) + ".prn");

    public static async Task InstallAsync(InfEntry e)
    {
        Directory.CreateDirectory(CaptureService.CaptureDir);
        var port = PortPath(e.Model);
        // Mỗi bước bọc try/catch để thông báo lỗi nói rõ bước nào hỏng.
        var script =
            "$ErrorActionPreference = 'Stop'; " +
            $"if (Get-Printer -Name {Q(e.Model)} -ErrorAction SilentlyContinue) {{ throw 'Máy in cùng tên đã có trong Windows' }}; " +
            $"if (-not (Get-PrinterDriver -Name {Q(e.Model)} -ErrorAction SilentlyContinue)) {{ " +
              $"try {{ $o = (& pnputil.exe /add-driver {Q(e.InfPath)} /install 2>&1 | Out-String).Trim(); " +
                "if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 3010) { throw ('pnputil mã ' + $LASTEXITCODE + ': ' + $o) } } " +
              "catch { throw ('[Nạp driver vào kho] ' + $_.Exception.Message) }; " +
              $"try {{ Add-PrinterDriver -Name {Q(e.Model)} }} " +
              "catch { throw ('[Thêm driver máy in] ' + $_.Exception.Message) } }; " +
            $"try {{ if (-not (Get-PrinterPort -Name {Q(port)} -ErrorAction SilentlyContinue)) {{ Add-PrinterPort -Name {Q(port)} }} }} " +
            "catch { throw ('[Tạo cổng file] ' + $_.Exception.Message) }; " +
            $"try {{ Add-Printer -Name {Q(e.Model)} -DriverName {Q(e.Model)} -PortName {Q(port)} }} " +
            "catch { throw ('[Thêm máy in] ' + $_.Exception.Message) }";
        var r = await CaptureService.RunPsAsync(script);
        if (r.Exit != 0) throw new InvalidOperationException(r.Err.Length > 0 ? r.Err : "Lỗi không rõ");
    }
}
