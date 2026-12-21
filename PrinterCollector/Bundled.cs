using System.Reflection;

namespace PrinterCollector;

// Các file đi kèm (SumatraPDF.exe, 7z.exe, 7z.dll). Bản 1 file exe nhúng chúng làm resource và giải ra %TEMP%\PrinterCollector\bin;
// bản build thường (không nhúng) dùng file cạnh app.
static class Bundled
{
    static readonly string Dir = Path.Combine(Path.GetTempPath(), "PrinterCollector", "bin");

    public static string Find(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var res = asm.GetManifestResourceStream("bundled/" + name);
        if (res == null) return Path.Combine(AppContext.BaseDirectory, name);

        var target = Path.Combine(Dir, name);
        try
        {
            if (!File.Exists(target) || new FileInfo(target).Length != res.Length)
            {
                Directory.CreateDirectory(Dir);
                using var fs = File.Create(target);
                res.CopyTo(fs);
            }
        }
        catch (IOException) { } // đang được tiến trình khác dùng: giữ bản đã giải
        return target;
    }
}
