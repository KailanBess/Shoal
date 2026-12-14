using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FishNet.Linux.Core;

public sealed class PdfPasswordRequiredException : IOException
{ public PdfPasswordRequiredException() : base("This PDF requires an opening password.") { } }

// Password bytes travel through a private child stdin pipe, never arguments or
// a password file. Decrypted PDF bytes are bounded and held in application memory.
public sealed class ProtectedPdf : IDisposable
{
    private byte[]? bytes;
    public int Pages { get; }
    private ProtectedPdf(byte[] bytes, int pages) { this.bytes = bytes; Pages = pages; }
    public static ProcessStartInfo StartInfo(string path)
    {
        path = Shoal.Utilities.Core.Paths.Regular(path);
        var start = new ProcessStartInfo("/usr/bin/prlimit") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["LC_ALL"] = "C";
        foreach (string argument in new[] { "--as=1073741824", "--cpu=20", "--", "/usr/bin/qpdf", "--password-file=-", "--decrypt", path, "-" }) start.ArgumentList.Add(argument);
        return start;
    }
    public static async Task<ProtectedPdf> Open(string path, string password, CancellationToken token = default)
    {
        path = Shoal.Utilities.Core.Paths.Regular(path);
        if (password.Length > 1024 || password.IndexOfAny(['\r', '\n', '\0']) >= 0 || new FileInfo(path).Length > 512L * 1024 * 1024) throw new IOException("PDF/password exceeds supported bounds.");
        byte[] secret = Encoding.UTF8.GetBytes(password + "\n"); byte[]? decoded = null;
        try
        {
            decoded = await Decrypt(path, secret, token);
            var info = await NativeProcess.Run("/usr/bin/prlimit", ["--as=1073741824", "--cpu=20", "--", "/usr/bin/pdfinfo", "-"], TimeSpan.FromSeconds(30), token, decoded);
            var match = Regex.Match(info.Output, "^Pages:\\s+([0-9]+)\\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (info.ExitCode != 0 || info.Truncated || !match.Success || !int.TryParse(match.Groups[1].Value, out int pages) || pages is < 1 or > 10000) throw new IOException("Decrypted PDF page count could not be verified.");
            var document = new ProtectedPdf(decoded, pages); decoded = null; return document;
        }
        finally { CryptographicOperations.ZeroMemory(secret); if (decoded != null) CryptographicOperations.ZeroMemory(decoded); }
    }
    private static Task<byte[]> Decrypt(string path, byte[] secret, CancellationToken token) =>
        Decrypt(StartInfo(path), secret, TimeSpan.FromSeconds(30), token);

    // Internal seam for generated child-process regression fixtures. Product
    // calls always use the fixed qpdf/prlimit configuration above.
    internal static async Task<byte[]> Decrypt(ProcessStartInfo start, byte[] secret, TimeSpan limit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(limit);
        using var process = Process.Start(start) ?? throw new IOException("The protected PDF backend could not start.");
        using var output = new MemoryStream(); var buffer = new byte[81920];
        async Task ReadOutput()
        {
            try
            {
                int count;
                while ((count = await process.StandardOutput.BaseStream.ReadAsync(buffer, timeout.Token)) != 0)
                { if (output.Length + count > 256L * 1024 * 1024) { timeout.Cancel(); throw new IOException("Decrypted PDF exceeds the 256 MiB memory limit."); } output.Write(buffer, 0, count); }
            }
            finally { CryptographicOperations.ZeroMemory(buffer); }
        }
        async Task DrainError()
        {
            var errorBuffer = new char[4096];
            try { while (await process.StandardError.ReadAsync(errorBuffer.AsMemory(), timeout.Token) != 0) { Array.Clear(errorBuffer); } }
            finally { Array.Clear(errorBuffer); }
        }
        async Task Feed() { try { await process.StandardInput.BaseStream.WriteAsync(secret, timeout.Token); } finally { process.StandardInput.Close(); } }
        var read = ReadOutput(); var error = DrainError(); var feed = Feed();
        try
        {
            await process.WaitForExitAsync(timeout.Token); await read; await error; try { await feed; } catch (IOException) when (process.HasExited) { }
            if (process.ExitCode != 0 || output.Length == 0) throw new IOException("The PDF could not be opened with that password, or the native parser rejected it. No password or decrypted PDF was saved.");
            return output.ToArray();
        }
        catch
        {
            // Cancel every pipe operation before waiting for cleanup. A parser
            // descendant can inherit stderr; killing just the parent leaves its
            // pipe open, and the previous uncancellable drain waited for it.
            timeout.Cancel();
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            await process.WaitForExitAsync(CancellationToken.None);
            try { await Task.WhenAll(read, error, feed); } catch (Exception) { }
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(output.GetBuffer().AsSpan(0, checked((int)output.Length))); }
    }
    public async Task<byte[]> Preview(int page, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(bytes == null, this);
        return await VisualMedia.PreviewPdfBytes(bytes!, page, Pages, token);
    }
    public void Dispose() { if (bytes != null) { CryptographicOperations.ZeroMemory(bytes); bytes = null; } }
}
