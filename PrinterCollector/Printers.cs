using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace PrinterCollector;

record PrinterInfo(string Name, string DriverName, string PortName);

static class PrinterService
{
    // Cổng file = cổng Local Port có tên là đường dẫn file, ví dụ C:\PrnCapture\Canon LBP2900.prn
    public static bool IsFilePort(string portName) =>
        portName.Length > 3 && char.IsLetter(portName[0]) && portName[1] == ':' && portName[2] == '\\';

    static readonly string[] BlockedDrivers =
    {
        "Microsoft IPP Class Driver", "Microsoft Print To PDF", "Microsoft Virtual Print Class Driver",
        "Microsoft XPS Document Writer", "Send to Microsoft OneNote",
    };
    static readonly string[] BlockedPortPrefixes = { "WSD", "nul:", "Microsoft.", "XPSPort:", "SHRFAX:", "http", "ipp" };

    // Máy in có thể lấy dữ liệu PRN: đã dùng cổng file, hoặc không thuộc nhóm máy in ảo/mạng bị chặn.
    public static bool IsCapturable(PrinterInfo p) =>
        IsFilePort(p.PortName) ||
        (!BlockedDrivers.Any(d => p.DriverName.StartsWith(d, StringComparison.OrdinalIgnoreCase)) &&
         !BlockedPortPrefixes.Any(x => p.PortName.StartsWith(x, StringComparison.OrdinalIgnoreCase)));

    // Lấy danh sách máy in đã cài bằng Get-Printer (PowerShell), không cần thêm thư viện NuGet.
    public static async Task<List<PrinterInfo>> ListAsync()
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList =
            {
                "-NoProfile", "-NonInteractive", "-Command",
                "[Console]::OutputEncoding=[Text.Encoding]::UTF8; Get-Printer | Select-Object Name,DriverName,PortName | ConvertTo-Json -Compress",
            },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được powershell.exe");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        var json = (await outTask).Trim().TrimStart('\uFEFF');
        if (p.ExitCode != 0) throw new InvalidOperationException((await errTask).Trim());
        if (json.Length == 0) return new List<PrinterInfo>();

        using var doc = JsonDocument.Parse(json);
        // Một máy in thì PowerShell trả về object, nhiều máy in thì trả về mảng.
        var elements = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToList()
            : new List<JsonElement> { doc.RootElement };

        return elements
            .Select(e => new PrinterInfo(Str(e, "Name"), Str(e, "DriverName"), Str(e, "PortName")))
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    static string Str(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
