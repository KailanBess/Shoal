using Shoal.Utilities.Core;
using System.Globalization;
using System.Text.RegularExpressions;

namespace FishNet.Linux.Core;

public sealed record PhotoInformation(int Width, int Height, int Frames, long Bytes);
public sealed record PhotoEdit(int QuarterTurns = 0, int X = 0, int Y = 0, int Width = 0, int Height = 0, int Brightness = 0);
public static class VisualMedia
{
    private static byte[] Snapshot(string path, int limit)
    {
        using var input = new FileStream(Paths.Regular(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > limit) throw new IOException("The selected file exceeds its supported size.");
        var bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new IOException("The file changed while reading."); return bytes;
    }
    private static string Coder(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    { ".png" => "png", ".jpg" or ".jpeg" => "jpeg", ".webp" => "webp", ".bmp" => "bmp", ".gif" => "gif", ".tif" or ".tiff" => "tiff", ".heic" => "heic", _ => throw new IOException("Choose a supported photo format.") };
    private static string TemporaryDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "fishnet-view-" + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(path)) throw new IOException("Temporary preview path already exists.");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path); else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
    private static async Task<ProcessResult> ImageTool(string tool, IEnumerable<string> args, byte[] bytes, CancellationToken token)
    {
        var limited = new List<string> { "--as=1073741824", "--cpu=20", "--fsize=67108864", "--", "/usr/bin/" + tool };
        limited.AddRange(["-limit", "memory", "128MiB", "-limit", "map", "256MiB", "-limit", "disk", "512MiB", "-limit", "time", "20"]); limited.AddRange(args);
        var result = await NativeProcess.Run("/usr/bin/prlimit", limited, TimeSpan.FromSeconds(30), token, bytes);
        if (result.ExitCode != 0 || result.Truncated) throw new IOException("Photo operation failed; the source was preserved. Native tool: " + result.Error);
        return result;
    }
    private static async Task<PhotoInformation> Information(byte[] bytes, string coder, CancellationToken token)
    {
        // Force the selected raster coder and feed bytes through stdin, so filenames
        // cannot become ImageMagick options, URL coders or frame selectors.
        var result = await ImageTool("identify", ["-ping", "-format", "%w %h %n %[orientation]\n", coder + ":-"], bytes, token);
        string[] parts = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (parts.Length < 3 || !int.TryParse(parts[0], out int width) || !int.TryParse(parts[1], out int height) || !int.TryParse(parts[2], out int frames) ||
            width <= 0 || height <= 0 || (long)width * height > 100L * 1024 * 1024 || frames is < 1 or > 200 || frames > 1 && (long)width * height > 4L * 1024 * 1024)
            throw new IOException("Photo dimensions/frame count exceed supported limits or could not be observed.");
        if (parts.Length >= 4 && parts[3] is "LeftTop" or "RightTop" or "RightBottom" or "LeftBottom") (width, height) = (height, width);
        return new(width, height, frames, bytes.Length);
    }
    public static Task<PhotoInformation> Information(string path, CancellationToken token = default) => Information(Snapshot(path, 64 * 1024 * 1024), Coder(path), token);
    public static async Task<byte[]> PreviewPhoto(string path, CancellationToken token = default)
    {
        return await PreviewBytes(Snapshot(path, 64 * 1024 * 1024), Coder(path), token);
    }
    public static Task<byte[]> PreviewCover(byte[] bytes, string mime, CancellationToken token = default)
    {
        if (bytes.Length > 8 * 1024 * 1024) throw new IOException("Cover exceeds 8 MiB.");
        return PreviewBytes(bytes, mime == "image/png" ? "png" : mime == "image/jpeg" ? "jpeg" : throw new IOException("Only PNG/JPEG covers are supported."), token);
    }
    private static async Task<byte[]> PreviewBytes(byte[] bytes, string coder, CancellationToken token)
    {
        _ = await Information(bytes, coder, token); string folder = TemporaryDirectory();
        try
        {
            string output = Path.Combine(folder, "preview.png");
            await ImageTool("convert", [coder + ":-[0]", "-auto-orient", "-resize", "2048x2048>", "-strip", "png:" + output], bytes, token);
            return Snapshot(output, 64 * 1024 * 1024);
        }
        finally { Directory.Delete(folder, true); }
    }
    public static async Task ExportPhoto(string source, string destination, PhotoEdit edit, IEnumerable<string> protectedRoots, CancellationToken token = default)
    {
        byte[] bytes = Snapshot(source, 64 * 1024 * 1024); string coder = Coder(source); var info = await Information(bytes, coder, token);
        int width = edit.Width == 0 ? info.Width : edit.Width, height = edit.Height == 0 ? info.Height : edit.Height;
        if ((long)info.Width * info.Height > 16L * 1024 * 1024 || edit.QuarterTurns is < 0 or > 3 || edit.Brightness is < -100 or > 100 || edit.X < 0 || edit.Y < 0 || width <= 0 || height <= 0 || edit.X > info.Width - width || edit.Y > info.Height - height)
            throw new IOException("Use an image up to 16 megapixels, a crop inside its oriented dimensions and rotation 0–3 quarter turns.");
        string extension = Path.GetExtension(destination).ToLowerInvariant(); string outputCoder = extension == ".png" ? "png" : extension is ".jpg" or ".jpeg" ? "jpeg" : throw new IOException("Export a new PNG or JPEG copy.");
        if (Path.GetFullPath(source) == Path.GetFullPath(destination)) throw new IOException("The original photo is never overwritten.");
        string folder = TemporaryDirectory();
        try
        {
            string output = Path.Combine(folder, "edited" + extension);
            await ImageTool("convert", [coder + ":-[0]", "-auto-orient", "-crop", $"{width}x{height}+{edit.X}+{edit.Y}", "+repage", "-rotate", (edit.QuarterTurns * 90).ToString(CultureInfo.InvariantCulture),
                "-brightness-contrast", edit.Brightness.ToString(CultureInfo.InvariantCulture) + "x0", "-strip", outputCoder + ":" + output], bytes, token);
            await MediaFiles.ExportNew(destination, Snapshot(output, 64 * 1024 * 1024), protectedRoots, token);
        }
        finally { Directory.Delete(folder, true); }
    }
    public static async Task<int> PdfPages(string path, CancellationToken token = default)
    {
        Paths.Regular(path); if (new FileInfo(path).Length > 512L * 1024 * 1024) throw new IOException("PDF viewer supports files up to 512 MiB.");
        var result = await NativeProcess.Run("/usr/bin/prlimit", ["--as=1073741824", "--cpu=20", "--", "/usr/bin/pdfinfo", path], TimeSpan.FromSeconds(30), token);
        if (result.ExitCode != 0 && result.Error.Contains("password", StringComparison.OrdinalIgnoreCase)) throw new PdfPasswordRequiredException();
        var match = Regex.Match(result.Output, "^Pages:\\s+([0-9]+)\\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        if (result.ExitCode != 0 || result.Truncated || !match.Success || !int.TryParse(match.Groups[1].Value, out int pages) || pages is < 1 or > 10000)
            throw new IOException("PDF page information is unavailable. Native tool: " + result.Error);
        return pages;
    }
    public static async Task<byte[]> PreviewPdf(string path, int page, CancellationToken token = default)
    {
        int pages = await PdfPages(path, token); if (page < 1 || page > pages) throw new ArgumentOutOfRangeException(nameof(page)); string folder = TemporaryDirectory();
        try
        {
            string output = Path.Combine(folder, "page"); string number = page.ToString(CultureInfo.InvariantCulture);
            var result = await NativeProcess.Run("/usr/bin/prlimit", ["--as=1073741824", "--cpu=20", "--fsize=67108864", "--", "/usr/bin/pdftoppm", "-png", "-singlefile", "-f", number, "-l", number, "-scale-to", "2048", path, output], TimeSpan.FromSeconds(30), token);
            if (result.ExitCode != 0) throw new IOException("PDF render failed: " + result.Error);
            return Snapshot(output + ".png", 64 * 1024 * 1024);
        }
        finally { Directory.Delete(folder, true); }
    }
    internal static async Task<byte[]> PreviewPdfBytes(byte[] bytes, int page, int pages, CancellationToken token)
    {
        if (page < 1 || page > pages) throw new ArgumentOutOfRangeException(nameof(page)); string folder = TemporaryDirectory();
        try
        {
            string output = Path.Combine(folder, "page"); string number = page.ToString(CultureInfo.InvariantCulture);
            var result = await NativeProcess.Run("/usr/bin/prlimit", ["--as=1073741824", "--cpu=20", "--fsize=67108864", "--", "/usr/bin/pdftoppm", "-png", "-singlefile", "-f", number, "-l", number, "-scale-to", "2048", "-", output], TimeSpan.FromSeconds(30), token, bytes);
            if (result.ExitCode != 0) throw new IOException("Protected PDF page render failed."); return Snapshot(output + ".png", 64 * 1024 * 1024);
        }
        finally { Directory.Delete(folder, true); }
    }
}
