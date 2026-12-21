using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PrinterCollector;

// Một model máy in tìm thấy trong file inf.
record InfEntry(string Model, string Manufacturer, string Arch, string InfPath, string Source)
{
    public string Key => $"{Model}|{Arch}|{InfPath}";
}

// Gọi 7z.exe (cạnh app, cần cả 7z.dll).
static class SevenZip
{
    static string Exe => Path.Combine(AppContext.BaseDirectory, "7z.exe");
    public static bool Available => File.Exists(Exe) && File.Exists(Path.Combine(AppContext.BaseDirectory, "7z.dll"));

    public static async Task<(int Exit, string Out)> RunAsync(IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được 7z.exe");
        p.StandardInput.Close(); // file có mật khẩu thì lỗi ngay, không treo chờ nhập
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
        _ = await e;
        return (p.ExitCode, await o);
    }
}

// Đọc file inf, lấy các model máy in (chỉ inf có Class=Printer).
static class InfParser
{
    const string PrinterClassGuid = "{4d36e979-e325-11ce-bfc1-08002be10318}";

    // Trả về null nếu không phải inf máy in.
    public static List<(string Model, string Mfg, string Arch)>? Parse(string path)
    {
        if (new FileInfo(path).Length > 50 * 1024 * 1024) return null;
        var sections = ReadSections(ReadText(path));

        bool isPrinter = false;
        if (sections.TryGetValue("Version", out var ver))
        {
            foreach (var l in ver)
            {
                var kv = SplitKv(l);
                if (kv == null) continue;
                var val = Unquote(kv.Value.Value);
                if (kv.Value.Key.Equals("Class", StringComparison.OrdinalIgnoreCase) && val.Equals("Printer", StringComparison.OrdinalIgnoreCase)) isPrinter = true;
                if (kv.Value.Key.Equals("ClassGUID", StringComparison.OrdinalIgnoreCase) && val.ToLowerInvariant() == PrinterClassGuid) isPrinter = true;
            }
        }
        if (!isPrinter) return null;

        // [Strings] trước, các [Strings.xxxx] sau (không ghi đè)
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in sections.Keys.OrderBy(n => n.Equals("Strings", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
        {
            if (!name.StartsWith("Strings", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var l in sections[name])
            {
                var kv = SplitKv(l);
                if (kv != null) strings.TryAdd(kv.Value.Key, Unquote(kv.Value.Value));
            }
        }
        string Expand(string s) =>
            Unquote(Regex.Replace(Unquote(s), "%([^%]+)%", m => strings.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value));

        var result = new List<(string, string, string)>();
        if (!sections.TryGetValue("Manufacturer", out var mf)) return result;
        foreach (var line in mf)
        {
            var kv = SplitKv(line);
            if (kv == null) continue;
            var mfgName = Expand(kv.Value.Key);
            var parts = kv.Value.Value.Split(',').Select(x => x.Trim()).ToArray();
            var baseName = parts[0];
            var targets = parts.Length > 1
                ? parts.Skip(1).Select(d => (Section: baseName + "." + d, Arch: ArchOf(d))).ToList()
                : new List<(string Section, string Arch)> { (baseName, "Mọi") };
            foreach (var t in targets)
            {
                if (!sections.TryGetValue(t.Section, out var models)) continue;
                foreach (var m in models)
                {
                    var mk = SplitKv(m);
                    if (mk == null) continue;
                    var model = Expand(mk.Value.Key);
                    if (model.Length > 0) result.Add((model, mfgName, t.Arch));
                }
            }
        }
        return result;
    }

    static string ArchOf(string decoration)
    {
        var l = decoration.ToLowerInvariant();
        if (l.Contains("amd64")) return "x64";
        if (l.Contains("arm64")) return "ARM64";
        if (l.Contains("x86")) return "x86";
        if (l.Contains("ia64")) return "IA64";
        return "Mọi";
    }

    static string ReadText(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        return Encoding.Latin1.GetString(b);
    }

    static Dictionary<string, List<string>> ReadSections(string text)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        List<string>? cur = null;
        string? pending = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = StripComment(raw).Trim();
            if (pending != null) { line = pending + line; pending = null; }
            if (line.EndsWith('\\')) { pending = line[..^1]; continue; }
            if (line.Length == 0) continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                var name = line[1..^1].Trim();
                if (!sections.TryGetValue(name, out cur)) { cur = new List<string>(); sections[name] = cur; }
                continue;
            }
            cur?.Add(line);
        }
        return sections;
    }

    static string StripComment(string line)
    {
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') q = !q;
            else if (line[i] == ';' && !q) return line[..i];
        }
        return line;
    }

    static (string Key, string Value)? SplitKv(string line)
    {
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') q = !q;
            else if (line[i] == '=' && !q) return (line[..i].Trim(), line[(i + 1)..].Trim());
        }
        return null;
    }

    static string Unquote(string s)
    {
        s = s.Trim();
        return s.Length >= 2 && s[0] == '"' && s[^1] == '"' ? s[1..^1] : s;
    }
}

static class DriverService
{
    // Tên các driver máy in đang cài trên máy.
    public static async Task<HashSet<string>> ListAsync()
    {
        var r = await CaptureService.RunPsAsync("Get-PrinterDriver | ForEach-Object { $_.Name }");
        if (r.Exit != 0) throw new InvalidOperationException(r.Err);
        return r.Out.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}

// Quét thư mục: file inf, và file nén / exe tự giải nén (giải nén vào %TEMP%\PrinterCollector\scan).
class Scanner
{
    static readonly string Host = RuntimeInformation.OSArchitecture switch
    {
        Architecture.Arm64 => "ARM64",
        Architecture.X86 => "x86",
        _ => "x64",
    };
    static readonly string[] ArchiveExt = { ".zip", ".rar", ".7z", ".cab" };
    const int MaxDepth = 2; // file nén lồng trong file nén

    public static string TempRoot => Path.Combine(Path.GetTempPath(), "PrinterCollector", "scan");

    readonly string root;
    readonly bool recurse, archives, exes;
    readonly IProgress<string> progress;
    readonly CancellationToken ct;
    readonly HashSet<string> seen = new();
    int counter, reported;

    public List<InfEntry> Entries { get; } = new();
    public List<string> Warnings { get; } = new();
    public int InfCount { get; private set; }

    public Scanner(string root, bool recurse, bool archives, bool exes, IProgress<string> progress, CancellationToken ct)
    {
        this.root = root;
        this.recurse = recurse;
        this.archives = archives;
        this.exes = exes;
        this.progress = progress;
        this.ct = ct;
    }

    public static void CleanTemp()
    {
        try { if (Directory.Exists(TempRoot)) Directory.Delete(TempRoot, true); } catch { }
    }

    public Task RunAsync() => WalkAsync(root, "", recurse, 0);

    async Task WalkAsync(string dir, string prefix, bool recursive, int depth)
    {
        var opt = new EnumerationOptions
        {
            RecurseSubdirectories = recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        foreach (var file in Directory.EnumerateFiles(dir, "*", opt))
        {
            ct.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(file).ToLowerInvariant();
            var display = prefix + Path.GetRelativePath(dir, file);
            if (ext == ".inf")
            {
                ParseInf(file, display);
            }
            else if (archives && depth < MaxDepth && ArchiveExt.Contains(ext))
            {
                await ExtractAndWalkAsync(file, display, null, depth);
            }
            else if (exes && depth < MaxDepth && ext == ".exe")
            {
                var type = await DetectSfxAsync(file);
                if (type != null) await ExtractAndWalkAsync(file, display, type, depth);
            }
        }
    }

    void ParseInf(string file, string display)
    {
        if (++reported % 10 == 0) progress.Report("Đang đọc: " + display);
        try
        {
            var models = InfParser.Parse(file);
            if (models == null) return;
            InfCount++;
            foreach (var (model, mfg, arch) in models)
            {
                if (arch != "Mọi" && arch != Host) continue;
                var entry = new InfEntry(model, mfg, arch, file, display);
                if (seen.Add(entry.Key)) Entries.Add(entry);
            }
        }
        catch (Exception ex)
        {
            Warnings.Add($"Không đọc được {display}: {ex.Message}");
        }
    }

    async Task ExtractAndWalkAsync(string file, string display, string? type, int depth)
    {
        var outDir = Path.Combine(TempRoot, (++counter).ToString());
        Directory.CreateDirectory(outDir);
        progress.Report("Đang giải nén: " + display);
        var args = new List<string> { "x", "-y", "-aoa", "-bd", "-o" + outDir };
        if (type != null) args.Add("-t" + type);
        args.Add(file);
        var r = await SevenZip.RunAsync(args, ct);
        if (r.Exit > 1)
        {
            Warnings.Add($"Không giải nén được {display} (7z mã lỗi {r.Exit})");
            return;
        }
        await WalkAsync(outDir, display + " › ", true, depth + 1);
    }

    // exe tự giải nén: tìm chữ ký file nén bên trong, rồi nhờ 7z xác nhận. Trả về loại nén hoặc null.
    async Task<string?> DetectSfxAsync(string file)
    {
        foreach (var type in SignatureTypes(file))
        {
            var r = await SevenZip.RunAsync(new[] { "l", "-slt", "-bd", "-t" + type, file }, ct);
            if (r.Exit <= 1) return type;
        }
        return null;
    }

    static List<string> SignatureTypes(string path)
    {
        var sigs = new (string Type, byte[] Sig)[]
        {
            ("7z", new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }),
            ("zip", new byte[] { 0x50, 0x4B, 0x03, 0x04 }),
            ("rar5", new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01 }),
            ("rar", new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00 }),
            ("cab", new byte[] { 0x4D, 0x53, 0x43, 0x46, 0x00, 0x00, 0x00, 0x00 }),
        };
        var found = new List<string>();
        const int chunk = 4 * 1024 * 1024;
        const int overlap = 16;
        var buf = new byte[chunk + overlap];
        int keep = 0;
        try
        {
            using var fs = File.OpenRead(path);
            while (true)
            {
                int n = fs.Read(buf, keep, chunk);
                if (n <= 0) break;
                var span = buf.AsSpan(0, keep + n);
                foreach (var (type, sig) in sigs)
                    if (!found.Contains(type) && span.IndexOf(sig) >= 0) found.Add(type);
                keep = Math.Min(overlap, span.Length);
                span[^keep..].CopyTo(buf);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return found;
    }
}
