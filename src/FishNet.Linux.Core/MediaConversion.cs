using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Shoal.Utilities.Core;

namespace FishNet.Linux.Core;

public sealed record ProcessResult(int ExitCode, string Output, string Error, bool Truncated);
public static class NativeProcess
{
    public static async Task<ProcessResult> Run(string executable, IEnumerable<string> arguments, TimeSpan limit, CancellationToken token, byte[]? input = null)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(limit);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input != null };
        start.Environment["LC_ALL"] = "C";
        foreach (string arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("The native media tool could not start.");
        bool truncated = false;
        async Task<string> Read(StreamReader reader)
        {
            var output = new StringBuilder(); var buffer = new char[4096]; int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory(), timeout.Token)) != 0)
            { int keep = Math.Min(count, 65536 - output.Length); if (keep > 0) output.Append(buffer, 0, keep); if (keep != count) truncated = true; }
            return output.ToString();
        }
        var stdout = Read(process.StandardOutput); var stderr = Read(process.StandardError);
        async Task Feed()
        { if (input != null) { try { await process.StandardInput.BaseStream.WriteAsync(input, timeout.Token); } finally { process.StandardInput.Close(); } } }
        var feed = Feed();
        try { await process.WaitForExitAsync(timeout.Token); }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            try { await Task.WhenAll(stdout, stderr, feed); } catch (Exception) { }
            throw;
        }
        try { await feed; } catch (IOException) when (process.HasExited) { } // a decoder may intentionally stop reading after its selected frame
        return new(process.ExitCode, await stdout, await stderr, truncated);
    }
}
public enum MediaFormat { Wav, Mp3, Mp4, M4a, Flac, Wmv }
public sealed record ConversionResult(string Path, long Bytes, string Sha256, double? Duration);
public static class MediaConversion
{
    public static string Extension(MediaFormat format) => format switch { MediaFormat.Wav => ".wav", MediaFormat.Mp3 => ".mp3", MediaFormat.Mp4 => ".mp4", MediaFormat.M4a => ".m4a", MediaFormat.Flac => ".flac", MediaFormat.Wmv => ".wmv", _ => throw new ArgumentOutOfRangeException(nameof(format)) };
    public static (string Source, string Destination) Review(string source, string destination, MediaFormat format, IEnumerable<string> protectedRoots)
    {
        source = Paths.Regular(source); destination = Path.GetFullPath(destination); Paths.RefuseLinks(destination);
        if (MediaFiles.Kind(source) is not ("Music" or "Videos") || new FileInfo(source).Length > 512L * 1024 * 1024) throw new IOException("Choose local audio/video media up to 512 MiB.");
        if (!Path.GetExtension(destination).Equals(Extension(format), StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose the output extension matching the selected format.");
        if (source == destination || File.Exists(destination) || Directory.Exists(destination) || protectedRoots.Any(r => destination == Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)) || destination.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)) + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new IOException("Choose a new output outside source, program and profile files. Existing files are preserved.");
        return (source, destination);
    }
    public static async Task<ConversionResult> Convert(string source, string destination, MediaFormat format, IEnumerable<string> protectedRoots, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested(); (source, destination) = Review(source, destination, format, protectedRoots);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, ".fishnet-convert-" + Guid.NewGuid().ToString("N") + Extension(format));
        try
        {
            using (var reserve = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var args = new List<string> { "--as=2147483648", "--fsize=1073741824", "--cpu=1800", "--", "/usr/bin/ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error", "-max_alloc", "134217728", "-threads", "2", "-protocol_whitelist", "file,pipe", "-i", source };
            if (format is MediaFormat.Mp3 or MediaFormat.Wav or MediaFormat.M4a or MediaFormat.Flac)
            {
                string encoder = format switch { MediaFormat.Wav => "pcm_s16le", MediaFormat.Mp3 => "libmp3lame", MediaFormat.M4a => "aac", _ => "flac" };
                string muxer = format switch { MediaFormat.Wav => "wav", MediaFormat.Mp3 => "mp3", MediaFormat.M4a => "ipod", _ => "flac" };
                args.AddRange(["-map", "0:a:0", "-vn", "-c:a", encoder, "-f", muxer]);
            }
            else if (format == MediaFormat.Wmv) args.AddRange(["-map", "0:v:0?", "-map", "0:a:0?", "-c:v", "wmv2", "-c:a", "wmav2", "-ar", "44100", "-b:a", "128k", "-f", "asf"]);
            else args.AddRange(["-map", "0:v:0?", "-map", "0:a:0?", "-c:v", "libx264", "-c:a", "aac", "-movflags", "+faststart", "-f", "mp4"]);
            args.AddRange(["-threads", "2", "-y", temporary]); // only our uniquely reserved temporary output
            var conversion = await NativeProcess.Run("/usr/bin/prlimit", args, TimeSpan.FromMinutes(30), token);
            if (conversion.ExitCode != 0) throw new IOException("Conversion failed; source and prior destination were preserved. Native tool: " + conversion.Error);
            if (new FileInfo(Paths.Regular(temporary)).Length == 0) throw new IOException("The native converter produced no output.");
            var probe = await NativeProcess.Run("/usr/bin/ffprobe", ["-v", "error", "-protocol_whitelist", "file,pipe", "-show_entries", "format=duration:stream=codec_type", "-of", "json", temporary], TimeSpan.FromSeconds(30), token);
            if (probe.ExitCode != 0 || probe.Truncated) throw new IOException("Converted output could not be verified.");
            using var observation = JsonDocument.Parse(probe.Output);
            if (!observation.RootElement.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0) throw new IOException("Converted output contains no verified media stream.");
            double? duration = null;
            if (observation.RootElement.TryGetProperty("format", out var info) && info.TryGetProperty("duration", out var time) && double.TryParse(time.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double seconds) && double.IsFinite(seconds) && seconds >= 0) duration = seconds;
            token.ThrowIfCancellationRequested();
            string hash;
            using (var output = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            { hash = System.Convert.ToHexString(await SHA256.HashDataAsync(output, token)); output.Flush(true); }
            Paths.RefuseLinks(destination); File.Move(temporary, destination);
            return new(destination, new FileInfo(destination).Length, hash, duration);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

