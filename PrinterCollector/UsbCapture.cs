using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace PrinterCollector;

record UsbTarget(int PcapIndex, int Address, int Vid, int Pid);
record UsbResolved(string Name, string Status, UsbTarget? Target);
record UsbCaptureResult(long PcapBytes, long Packets, long OutBytes, long ActivityBytes);

// Gọi hàm hệ thống để đọc hub USB và hỏi USBPcap (port từ công cụ UsbProbe, đã thử trên máy thật).
static class UsbNative
{
    public static readonly Guid GuidUsbHub = new("F18A0E88-C30C-11D0-8815-00A0C906BED8");
    public const uint DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
    public const uint GENERIC_WRITE = 0x40000000, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;
    public static readonly IntPtr InvalidHandle = new(-1);

    public const uint IOCTL_USB_GET_NODE_INFORMATION = 0x220408;
    public const uint IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX = 0x220448;
    public const uint IOCTL_USBPCAP_GET_HUB_SYMLINK = 0x22200C;

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwnd, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid classGuid, uint index, ref SP_DEVICE_INTERFACE_DATA data);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);

    [DllImport("setupapi.dll")]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, int inSize, IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(IntPtr h);
}

// Đọc file pcap (định dạng USBPcap, linktype 249) đang được ghi dở: chỉ đi qua các gói đã đủ, đếm dữ liệu bulk OUT.
sealed class PcapScanner
{
    // Gói bulk OUT từ mức này trở xuống (lệnh hỏi trạng thái CAPT dài 4 byte...) không tính là "đang in".
    public const int SmallPacket = 8;

    readonly string path;
    readonly FileStream? bin;
    long offset;

    public long Packets, OutBytes, ActivityBytes;
    public DateTime LastActivity = DateTime.MinValue;

    public PcapScanner(string path, FileStream? bin)
    {
        this.path = path;
        this.bin = bin;
    }

    public void Feed()
    {
        if (!File.Exists(path)) return;
        byte[] buf;
        int n = 0;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length <= offset) return;
            fs.Position = offset;
            buf = new byte[fs.Length - offset];
            while (n < buf.Length)
            {
                int r = fs.Read(buf, n, buf.Length - n);
                if (r <= 0) break;
                n += r;
            }
        }
        catch (IOException)
        {
            return; // USBPcapCMD đang giữ file không cho đọc: thử lại lần sau (đọc hết sau khi dừng bắt)
        }
        int p = 0;
        if (offset == 0)
        {
            if (n < 24) return;
            if (BitConverter.ToUInt32(buf, 0) != 0xA1B2C3D4) throw new InvalidDataException("File bắt gói không phải pcap USBPcap");
            p = 24;
        }
        while (p + 16 <= n)
        {
            int incl = (int)BitConverter.ToUInt32(buf, p + 8);
            if (incl < 0 || p + 16 + incl > n) break;
            Parse(buf, p + 16, incl);
            p += 16 + incl;
        }
        offset += p;
    }

    // Gói USBPcap: headerLen(2) irpId(8) status(4) function(2) info(1) bus(2) device(2) endpoint(1) transfer(1) dataLength(4).
    void Parse(byte[] b, int s, int len)
    {
        if (len < 27) return;
        Packets++;
        int hl = BitConverter.ToUInt16(b, s);
        byte info = b[s + 16];
        byte ep = b[s + 21];
        byte tt = b[s + 22];
        int dl = (int)BitConverter.ToUInt32(b, s + 23);
        // bit0 của info = 1 là gói hoàn tất (từ thiết bị về). Dữ liệu gửi ra máy in nằm ở gói yêu cầu (bit0 = 0).
        bool bulkOut = (info & 1) == 0 && tt == 3 && (ep & 0x80) == 0;
        if (!bulkOut || dl <= 0 || hl + dl > len) return;
        OutBytes += dl;
        bin?.Write(b, s + hl, dl);
        if (dl > SmallPacket)
        {
            ActivityBytes += dl;
            LastActivity = DateTime.UtcNow;
        }
    }

    // Sau khi dừng bắt: cắt gói cuối bị cụt (nếu có) để file pcap hợp lệ.
    public void TrimPartialTail()
    {
        if (offset < 24 || !File.Exists(path)) return;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        if (fs.Length > offset) fs.SetLength(offset);
    }
}

// Bắt gói tin USB của máy in bằng USBPcapCMD (chỉ đúng địa chỉ thiết bị máy in), kèm tìm USBPcapN và địa chỉ từ máy in Windows.
static class UsbCaptureService
{
    public const string CmdPath = @"C:\Program Files\USBPcap\USBPcapCMD.exe";
    // Dữ liệu bulk OUT "lớn" ít hơn mức này coi như job in không đi tới giai đoạn gửi dữ liệu (huỷ, sai khổ giấy...).
    public const long MinJobBytes = 2048;
    const int MaxWaitSeconds = 180;

    public static bool CmdInstalled => File.Exists(CmdPath);

    // ---- Thiết bị \\.\USBPcapN ----

    public static bool PcapDeviceExists(int n)
    {
        var h = UsbNative.CreateFile($@"\\.\USBPcap{n}", 0xC0000000, 0, IntPtr.Zero, UsbNative.OPEN_EXISTING, 0, IntPtr.Zero);
        if (h != UsbNative.InvalidHandle)
        {
            UsbNative.CloseHandle(h);
            return true;
        }
        int err = Marshal.GetLastWin32Error();
        return err != 2 && err != 3; // 5 (thiếu quyền) hay 32 (đang bị dùng) nghĩa là thiết bị có tồn tại
    }

    public static int CountPcapDevices()
    {
        int c = 0;
        for (int i = 1; i <= 9; i++) if (PcapDeviceExists(i)) c++;
        return c;
    }

    static string? PcapSymlink(int n)
    {
        var h = UsbNative.CreateFile($@"\\.\USBPcap{n}", 0xC0000000, 0, IntPtr.Zero, UsbNative.OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == UsbNative.InvalidHandle) return null;
        try
        {
            const int size = 1024;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
                if (!UsbNative.DeviceIoControl(h, UsbNative.IOCTL_USBPCAP_GET_HUB_SYMLINK, IntPtr.Zero, 0, buf, size, out _, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(buf);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { UsbNative.CloseHandle(h); }
    }

    // ---- Đọc hub USB (SetupAPI + IOCTL của hub) ----

    record PortData(int Port, int Address, int Vid, int Pid);

    static List<string> ListHubPaths()
    {
        var result = new List<string>();
        var guid = UsbNative.GuidUsbHub;
        var set = UsbNative.SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, UsbNative.DIGCF_PRESENT | UsbNative.DIGCF_DEVICEINTERFACE);
        if (set == UsbNative.InvalidHandle || set == IntPtr.Zero) return result;
        try
        {
            for (uint i = 0; ; i++)
            {
                var data = new UsbNative.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<UsbNative.SP_DEVICE_INTERFACE_DATA>() };
                if (!UsbNative.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                UsbNative.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);
                if (required <= 0) continue;
                var buf = Marshal.AllocHGlobal(required);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA: cbSize (DWORD) rồi chuỗi WCHAR. cbSize = 8 (x64) hoặc 6 (x86).
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (UsbNative.SetupDiGetDeviceInterfaceDetail(set, ref data, buf, required, out _, IntPtr.Zero))
                    {
                        var p = Marshal.PtrToStringUni(buf + 4);
                        if (!string.IsNullOrEmpty(p)) result.Add(p);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { UsbNative.SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    static int GetPortCount(IntPtr h)
    {
        const int size = 128;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
            if (!UsbNative.DeviceIoControl(h, UsbNative.IOCTL_USB_GET_NODE_INFORMATION, buf, size, buf, size, out _, IntPtr.Zero)) return -1;
            return Marshal.ReadByte(buf, 4 + 2); // NodeType (4 byte) rồi USB_HUB_DESCRIPTOR: bLength, bDescriptorType, bNumberOfPorts
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static List<PortData> ReadPorts(string hubPath)
    {
        var list = new List<PortData>();
        var h = UsbNative.CreateFile(hubPath, UsbNative.GENERIC_WRITE, UsbNative.FILE_SHARE_WRITE, IntPtr.Zero, UsbNative.OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == UsbNative.InvalidHandle) return list;
        try
        {
            int ports = GetPortCount(h);
            const int size = 35 + 32 * 30;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                for (int port = 1; port <= ports; port++)
                {
                    for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
                    Marshal.WriteInt32(buf, 0, port);
                    if (!UsbNative.DeviceIoControl(h, UsbNative.IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX, buf, size, buf, size, out _, IntPtr.Zero)) continue;
                    if (Marshal.ReadInt32(buf, 31) != 1) continue; // chỉ cổng có thiết bị đang kết nối
                    list.Add(new PortData(port, (ushort)Marshal.ReadInt16(buf, 25), (ushort)Marshal.ReadInt16(buf, 4 + 8), (ushort)Marshal.ReadInt16(buf, 4 + 10)));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { UsbNative.CloseHandle(h); }
        return list;
    }

    // Chuẩn hoá để so sánh: chữ thường, bỏ tiền tố \\?\ hoặc \??\, đổi \ thành #, bỏ phần {GUID} cuối.
    static string NormHub(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace('\\', '#');
        while (s.StartsWith('#') || s.StartsWith('?')) s = s.Substring(1);
        int g = s.IndexOf("#{", StringComparison.Ordinal);
        if (g > 0) s = s.Substring(0, g);
        return s;
    }

    // ---- Ghép máy in Windows -> thiết bị USB -> USBPcapN + địa chỉ ----

    // Máy in cổng USBxxx -> thiết bị USBPRINT đang có mặt (InstanceId kết thúc bằng &<cổng>) -> thiết bị USB cha
    // (lấy thêm cha nếu là giao diện &MI_xx) -> số cổng vật lý, hub cha, và root hub ở trên cùng.
    const string ResolveScript = @"
$ErrorActionPreference='SilentlyContinue'
$out=@()
$ps = @(Get-Printer | Where-Object { $_.PortName -like 'USB*' })
$up = @(Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USBPRINT\*' })
foreach($p in $ps){
  $d = $up | Where-Object { $_.InstanceId -like ('*&' + $p.PortName) } | Select-Object -First 1
  $row=[ordered]@{Name=$p.Name;Port=$p.PortName;UsbPrintId=$null;PortNo=$null;HubId=$null;RootId=$null}
  if($d){
    $row.UsbPrintId=$d.InstanceId
    $par=(Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_Parent).Data
    if($par -match '&MI_'){ $par=(Get-PnpDeviceProperty -InstanceId $par -KeyName DEVPKEY_Device_Parent).Data }
    $row.PortNo=(Get-PnpDeviceProperty -InstanceId $par -KeyName DEVPKEY_Device_Address).Data
    $hub=(Get-PnpDeviceProperty -InstanceId $par -KeyName DEVPKEY_Device_Parent).Data
    $row.HubId=$hub
    $root=$hub; $g=0
    while($root -and ($root -notmatch 'ROOT_HUB') -and $g -lt 6){ $root=(Get-PnpDeviceProperty -InstanceId $root -KeyName DEVPKEY_Device_Parent).Data; $g++ }
    $row.RootId=$root
  }
  $out += New-Object psobject -Property $row
}
ConvertTo-Json -InputObject @($out) -Compress
";

    static bool IsUsbPort(PrinterInfo p) => p.PortName.StartsWith("USB", StringComparison.OrdinalIgnoreCase);

    static string Str(JsonElement el, string k) =>
        el.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // Trả về trạng thái và (nếu ghép được) đích bắt gói cho từng máy in. Cần quyền Administrator để hỏi \\.\USBPcapN.
    public static async Task<Dictionary<string, UsbResolved>> ResolveAsync(IEnumerable<PrinterInfo> printers, CancellationToken ct = default)
    {
        var list = printers.ToList();
        var result = new Dictionary<string, UsbResolved>();
        foreach (var pr in list.Where(p => !IsUsbPort(p)))
            result[pr.Name] = new UsbResolved(pr.Name, "Không phải cổng USB", null);
        var usbPrinters = list.Where(IsUsbPort).ToList();
        if (usbPrinters.Count == 0) return result;

        var r = await CaptureService.RunPsAsync(ResolveScript, ct);
        if (r.Exit != 0 || r.Out.Length == 0)
        {
            foreach (var pr in usbPrinters)
                result[pr.Name] = new UsbResolved(pr.Name, "Không dò được thiết bị USB: " + (r.Err.Length > 0 ? r.Err : "PowerShell không trả về gì"), null);
            return result;
        }

        var rows = Match(r.Out);
        foreach (var pr in usbPrinters)
            result[pr.Name] = rows.TryGetValue(pr.Name, out var rs) ? rs
                : new UsbResolved(pr.Name, "Không thấy thiết bị USB (máy in tắt hoặc rút?)", null);
        return result;
    }

    static Dictionary<string, UsbResolved> Match(string json)
    {
        var res = new Dictionary<string, UsbResolved>();
        var hubPorts = new Dictionary<string, List<PortData>>();
        foreach (var path in ListHubPaths()) hubPorts[NormHub(path)] = ReadPorts(path);
        var pcapOf = new Dictionary<string, int>();
        for (int i = 1; i <= 9; i++)
        {
            var sym = PcapSymlink(i);
            if (sym != null) pcapOf[NormHub(sym)] = i;
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return res;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var name = Str(el, "Name");
            if (Str(el, "UsbPrintId").Length == 0)
            {
                res[name] = new UsbResolved(name, "Không thấy thiết bị USB (máy in tắt hoặc rút?)", null);
                continue;
            }
            int portNo = el.TryGetProperty("PortNo", out var pn) && pn.ValueKind == JsonValueKind.Number ? pn.GetInt32() : -1;
            var hubKey = NormHub(Str(el, "HubId"));
            var rootKey = NormHub(Str(el, "RootId"));
            var key = hubKey.Length == 0 ? null : hubPorts.Keys.FirstOrDefault(k => k == hubKey || k.StartsWith(hubKey));
            if (key == null)
            {
                res[name] = new UsbResolved(name, "Không khớp hub USB nào trong Windows", null);
                continue;
            }
            var dev = hubPorts[key].FirstOrDefault(d => d.Port == portNo);
            if (dev == null)
            {
                res[name] = new UsbResolved(name, $"Hub có nhưng cổng {portNo} không thấy thiết bị", null);
                continue;
            }
            var pkey = rootKey.Length == 0 ? null : pcapOf.Keys.FirstOrDefault(k => k == rootKey || k.StartsWith(rootKey));
            if (pkey == null)
            {
                res[name] = new UsbResolved(name, "Chưa ghép được USBPcap (cần Administrator, hoặc USBPcap chưa hoạt động: khởi động lại máy?)", null);
                continue;
            }
            int idx = pcapOf[pkey];
            res[name] = new UsbResolved(name, $"USBPcap{idx} · địa chỉ {dev.Address} · {dev.Vid:X4}:{dev.Pid:X4}",
                new UsbTarget(idx, dev.Address, dev.Vid, dev.Pid));
        }
        return res;
    }

    // ---- Bắt gói tin cho một file PDF ----

    // Bắt đầu bắt USBPcap, in pdf bằng SumatraPDF (không đổi cổng máy in), đợi in xong, dừng bắt, lưu destPcap (và destPcap -> .usbout.bin).
    // Job không có dữ liệu in lớn thì ném lỗi, file pcap vẫn được giữ lại với tên <tên>.fail.pcap để xem.
    public static async Task<UsbCaptureResult> CaptureOneAsync(string sumatraExe, string printer, string pdf, UsbTarget t, string? paper,
        string destPcap, bool writeBin, CancellationToken ct)
    {
        Directory.CreateDirectory(CaptureService.CaptureDir);
        Directory.CreateDirectory(Path.GetDirectoryName(destPcap)!);
        // Bắt vào file tạm có tên đơn giản (không dấu cách, ngoặc) để USBPcapCMD không gặp vấn đề tên file, xong mới chuyển.
        var tmpPcap = Path.Combine(CaptureService.CaptureDir, $"_usb_{Guid.NewGuid():N}.pcap");
        var destBin = Path.ChangeExtension(destPcap, ".usbout.bin");
        var failPcap = Path.ChangeExtension(destPcap, ".fail.pcap");
        foreach (var f in new[] { destPcap, destBin, failPcap }) if (File.Exists(f)) File.Delete(f);

        FileStream? bin = writeBin ? new FileStream(destBin, FileMode.Create, FileAccess.Write, FileShare.Read) : null;
        var scanner = new PcapScanner(tmpPcap, bin);
        Process? cap = null;
        string? error = null;
        bool cancelled = false;
        try
        {
            cap = StartCapture(t, tmpPcap);
            if (!await WaitUntilAsync(() => File.Exists(tmpPcap) && new FileInfo(tmpPcap).Length >= 24, TimeSpan.FromSeconds(10), ct))
                throw new InvalidOperationException("USBPcap không tạo được file pcap (chạy Administrator chưa? đã khởi động lại sau khi cài USBPcap chưa? có chương trình khác đang bắt USBPcap" + t.PcapIndex + " không?)");

            await RunSumatraAsync(sumatraExe, printer, pdf, paper, ct);
            error = await WaitJobEndAsync(printer, scanner, ct);
            await Task.Delay(2000, ct); // chờ USBPcapCMD ghi nốt xuống file
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            throw;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            await StopCaptureAsync(cap, tmpPcap);
            try
            {
                scanner.Feed();
                scanner.TrimPartialTail();
            }
            catch (Exception ex) when (error == null && !cancelled)
            {
                error = "Đọc file pcap lỗi: " + ex.Message;
            }
            catch { }
            bin?.Dispose();
            if (cancelled || error != null) await ClearQueueAsync(printer);
            if (cancelled)
            {
                try { File.Delete(tmpPcap); } catch { }
                try { if (writeBin) File.Delete(destBin); } catch { }
            }
        }

        long len = File.Exists(tmpPcap) ? new FileInfo(tmpPcap).Length : 0;
        if (error == null && len <= 24)
            error = "File pcap rỗng (chỉ có header): sai địa chỉ thiết bị hoặc hub USBPcap?";
        if (error == null && scanner.ActivityBytes < MinJobBytes)
            error = $"Chỉ thấy {scanner.ActivityBytes} byte dữ liệu gửi ra máy in (dưới {MinJobBytes}): job có thể bị huỷ hoặc máy báo lỗi (khổ giấy, hết giấy...)";

        if (error != null)
        {
            if (len > 24)
            {
                try { File.Move(tmpPcap, failPcap, true); } catch { }
                error += " (đã giữ " + Path.GetFileName(failPcap) + ")";
            }
            else
            {
                try { File.Delete(tmpPcap); } catch { }
            }
            try { if (writeBin && File.Exists(destBin)) File.Delete(destBin); } catch { }
            throw new InvalidOperationException(error);
        }

        File.Move(tmpPcap, destPcap, true);
        return new UsbCaptureResult(len, scanner.Packets, scanner.OutBytes, scanner.ActivityBytes);
    }

    static Process StartCapture(UsbTarget t, string pcap)
    {
        if (!CmdInstalled) throw new FileNotFoundException("Chưa cài USBPcap: không thấy " + CmdPath);
        var psi = new ProcessStartInfo(CmdPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "-d", $@"\\.\USBPcap{t.PcapIndex}", "--devices", t.Address.ToString(), "--inject-descriptors", "-o", pcap },
        };
        return Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được USBPcapCMD.exe");
    }

    // USBPcapCMD không thoát bằng Ctrl+C hay taskkill thường, chỉ dừng khi bị buộc dừng (đã thử trên máy thật).
    // Diệt tiến trình mình đã chạy, rồi diệt thêm mọi USBPcapCMD có dòng lệnh chứa tên file tạm hoặc là con của nó.
    static async Task StopCaptureAsync(Process? cap, string tmpPcap)
    {
        int pid = -1;
        if (cap != null)
        {
            try { pid = cap.Id; } catch { }
            try { if (!cap.HasExited) cap.Kill(true); } catch { }
            try { cap.Dispose(); } catch { }
        }
        var script =
            "Get-CimInstance Win32_Process -Filter \"Name='USBPcapCMD.exe'\" | " +
            $"Where-Object {{ $_.CommandLine -like {CaptureService.Q("*" + Path.GetFileName(tmpPcap) + "*")} -or $_.ParentProcessId -eq {pid} }} | " +
            "ForEach-Object { Stop-Process -Id $_.ProcessId -Force }";
        try { await CaptureService.RunPsAsync(script); } catch { }
        await Task.Delay(300);
    }

    static async Task RunSumatraAsync(string sumatraExe, string printer, string pdf, string? paper, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(sumatraExe) { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-print-to");
        psi.ArgumentList.Add(printer);
        if (!string.IsNullOrEmpty(paper))
        {
            psi.ArgumentList.Add("-print-settings");
            psi.ArgumentList.Add("paper=" + paper);
        }
        psi.ArgumentList.Add("-silent");
        psi.ArgumentList.Add(pdf);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được SumatraPDF");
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

    // Đợi job in kết thúc. Trả về null nếu bình thường, hoặc thông báo lỗi.
    // Kết thúc khi: hàng đợi in trống và đã >= 3 giây không còn gói bulk OUT lớn (hỏi trạng thái 4 byte của Canon không tính).
    static async Task<string?> WaitJobEndAsync(string printer, PcapScanner scanner, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        DateTime? emptySince = null, badSince = null;
        await Task.Delay(1000, ct);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (sw.Elapsed.TotalSeconds > MaxWaitSeconds)
                return $"Quá {MaxWaitSeconds} giây job in vẫn chưa kết thúc";
            scanner.Feed();
            var (count, status) = await QueueAsync(printer, ct);
            var now = DateTime.UtcNow;
            if (count == 0)
            {
                emptySince ??= now;
                badSince = null;
            }
            else
            {
                emptySince = null;
                if (IsBadStatus(status)) badSince ??= now; else badSince = null;
            }
            bool idle = scanner.ActivityBytes > 0 && (now - scanner.LastActivity).TotalSeconds >= 3;
            if (count == 0 && idle) return null;
            if (count == 0 && scanner.ActivityBytes == 0 && (now - emptySince!.Value).TotalSeconds >= 10)
                return null; // hàng đợi trống mà không có dữ liệu in: để bước kiểm tra phía sau báo lỗi
            if (badSince != null && (now - badSince.Value).TotalSeconds >= 20)
                return $"Job in bị lỗi trong hàng đợi ({status}): thường do sai khổ giấy, hết giấy hoặc máy offline";
            await Task.Delay(500, ct);
        }
    }

    static bool IsBadStatus(string s) =>
        new[] { "Error", "Offline", "PaperOut", "UserIntervention", "BlockedDeviceQueue" }
            .Any(x => s.Contains(x, StringComparison.OrdinalIgnoreCase));

    static async Task<(int Count, string Status)> QueueAsync(string printer, CancellationToken ct)
    {
        var r = await CaptureService.RunPsAsync(
            $"$j=@(Get-PrintJob -PrinterName {CaptureService.Q(printer)}); \"$($j.Count)|\" + (($j | ForEach-Object {{ $_.JobStatus }}) -join ',')", ct);
        if (r.Exit != 0) return (-1, "");
        var parts = r.Out.Split('|', 2);
        return (int.TryParse(parts[0], out var c) ? c : -1, parts.Length > 1 ? parts[1] : "");
    }

    // Xoá job còn sót trong hàng đợi (job lỗi hoặc bị dừng) để khỏi in nhầm vào file kế tiếp.
    static async Task ClearQueueAsync(string printer)
    {
        try { await CaptureService.RunPsAsync($"Get-PrintJob -PrinterName {CaptureService.Q(printer)} | Remove-PrintJob"); } catch { }
    }

    static async Task<bool> WaitUntilAsync(Func<bool> cond, TimeSpan max, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < max)
        {
            if (cond()) return true;
            await Task.Delay(200, ct);
        }
        return cond();
    }

    // ---- Cài USBPcap ----

    public static async Task<(bool Ok, string Message)> InstallWithWingetAsync(CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo("winget.exe")
        {
            ArgumentList = { "install", "--id", "desowin.USBPcap", "--exact", "--silent", "--accept-package-agreements", "--accept-source-agreements" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        Process p;
        try
        {
            p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được winget");
        }
        catch (Win32Exception)
        {
            return (false, "Máy không có winget. Dùng nút \"Tải USBPcap\" để tải và cài thủ công.");
        }
        using (p)
        {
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
            var text = ((await o) + " " + (await e)).Trim();
            if (text.Length > 300) text = text.Substring(text.Length - 300);
            int code = p.ExitCode;
            if (code == 0 || code == 3010 || code == 1641)
                return (true, "Đã cài USBPcap. Cần khởi động lại Windows trước khi bắt gói tin lần đầu.");
            if (CmdInstalled)
                return (true, $"USBPcap đã có trên máy (winget trả mã {code}). Nếu chưa bắt được, hãy khởi động lại Windows.");
            return (false, $"winget lỗi (mã {code}): {text}");
        }
    }
}
