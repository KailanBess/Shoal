using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace Shoal.Utilities.Core;

public sealed record FileMove(string Source, string Destination, long Bytes, string Sha256);
public sealed record MoveResult(string Journal, FileMove[] Completed);

public static class FileMoves
{
    public static async Task<FileMove[]> PreviewAsync(IEnumerable<string> files, string? prefix, string? destination, CancellationToken token = default)
    {
        var input = files.Take(1001).ToArray();
        if (input.Length is < 1 or > 1000) throw new InvalidDataException("Select 1–1,000 files.");
        if (prefix == null && destination == null) throw new InvalidDataException("Enter a rename prefix or a destination.");
        if (prefix != null && (prefix.Length is < 1 or > 100 || prefix.IndexOfAny(['/', '\\', '\0']) >= 0 || prefix is "." or ".."))
            throw new InvalidDataException("Enter a prefix of 1–100 characters without path separators.");
        if (destination != null) { destination = Path.GetFullPath(destination); Paths.RefuseLinks(destination); if (!Directory.Exists(destination)) throw new DirectoryNotFoundException(); }
        var plan = new List<FileMove>(); var sources = new HashSet<string>(StringComparer.Ordinal); var targets = new HashSet<string>(StringComparer.Ordinal); long total = 0;
        foreach (string file in input)
        {
            token.ThrowIfCancellationRequested(); string source = Paths.Regular(file);
            if (!sources.Add(source)) throw new InvalidDataException("Each source may occur only once.");
            string target = Path.Combine(destination ?? Path.GetDirectoryName(source)!, (prefix ?? "") + Path.GetFileName(source));
            Paths.RefuseLinks(target);
            if (source == target || File.Exists(target) || Directory.Exists(target) || !targets.Add(target)) throw new IOException("A destination already exists or is duplicated. No files changed.");
            long bytes = new FileInfo(source).Length;
            if (bytes > 256L * 1024 * 1024 || (total += bytes) > 4L * 1024 * 1024 * 1024) throw new IOException("Move review supports up to 256 MiB per file and 4 GiB total.");
            plan.Add(new(source, target, bytes, await Digest(source, token)));
        }
        return plan.ToArray();
    }
    private static async Task<string> Digest(string file, CancellationToken token)
    {
        await using var input = new FileStream(Paths.Regular(file), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
        long size = input.Length;
        if (size > 256L * 1024 * 1024) throw new IOException("File exceeds the review size limit.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[81920]; long total = 0; int read;
        while ((read = await input.ReadAsync(buffer, token)) != 0)
        { total += read; if (total > size) throw new IOException("File changed during review."); hash.AppendData(buffer, 0, read); }
        if (total != size || input.Length != size) throw new IOException("File changed during review.");
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    public static async Task<MoveResult> ApplyAsync(FileMove[] plan, string recovery, CancellationToken token = default)
    {
        if (plan.Length is < 1 or > 1000 || plan.Any(p => p == null || p.Bytes is < 0 or > 256L * 1024 * 1024 || !Path.IsPathFullyQualified(p.Source) || !Path.IsPathFullyQualified(p.Destination) || p.Sha256 == null || !System.Text.RegularExpressions.Regex.IsMatch(p.Sha256, "^[A-F0-9]{64}$")) || plan.Sum(p => p.Bytes) > 4L * 1024 * 1024 * 1024 || plan.Select(p => p.Source).Distinct(StringComparer.Ordinal).Count() != plan.Length || plan.Select(p => p.Destination).Distinct(StringComparer.Ordinal).Count() != plan.Length)
            throw new InvalidDataException("Invalid move plan.");
        Paths.RefuseLinks(recovery); Directory.CreateDirectory(recovery);
        string journal = Path.Combine(recovery, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
        using var log = new FileStream(journal, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(journal, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        void Record(object value) { byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value) + "\n"); log.Write(bytes); log.Flush(true); }
        Record(new { Version = 1, Plan = plan, Note = "Path/progress records only, not file-content backups. Inspect both paths after interruption. Recovery never runs automatically." });
        SyncDirectory(recovery);
        var completed = new List<FileMove>();
        try
        {
            foreach (var move in plan)
            {
                token.ThrowIfCancellationRequested();
                if (move.Bytes is < 0 or > 256L * 1024 * 1024 || new FileInfo(Paths.Regular(move.Source)).Length != move.Bytes || await Digest(move.Source, token) != move.Sha256)
                    throw new IOException("A reviewed source changed. Review a new plan.");
                Paths.RefuseLinks(move.Destination);
                if (File.Exists(move.Destination) || Directory.Exists(move.Destination)) throw new IOException("A destination appeared after review; it was preserved.");
                string temporary = Path.Combine(Path.GetDirectoryName(move.Destination)!, ".shoal-move-" + Guid.NewGuid().ToString("N"));
                DateTime modified = File.GetLastWriteTimeUtc(move.Source);
                try
                {
                    await using (var input = new FileStream(Paths.Regular(move.Source), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous))
                    await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                    {
                        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(move.Source));
                        var buffer = new byte[81920]; long written = 0; int read;
                        while ((read = await input.ReadAsync(buffer, token)) != 0)
                        { written += read; if (written > move.Bytes) throw new IOException("Source changed while copying."); await output.WriteAsync(buffer.AsMemory(0, read), token); }
                        if (written != move.Bytes) throw new IOException("Source changed while copying.");
                        await output.FlushAsync(token); output.Flush(true);
                    }
                    if (await Digest(temporary, token) != move.Sha256) throw new IOException("Copy failed verification; source preserved.");
                    File.SetLastWriteTimeUtc(temporary, modified);
                    token.ThrowIfCancellationRequested(); Paths.RefuseLinks(move.Destination);
                    File.Move(temporary, move.Destination); // never overwrite a destination
                    SyncDirectory(Path.GetDirectoryName(move.Destination)!);
                    Record(new { State = "Copied", move.Source, move.Destination });
                    // After publication cancellation leaves two copies; never delete without rechecking.
                    token.ThrowIfCancellationRequested();
                    if (await Digest(move.Source, token) != move.Sha256) throw new IOException("Source changed; both files preserved for review.");
                    Paths.RefuseLinks(move.Source); File.Delete(move.Source);
                    SyncDirectory(Path.GetDirectoryName(move.Source)!);
                    completed.Add(move); Record(new { State = "Moved", move.Source, move.Destination });
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            Record(new { State = "Complete", Count = completed.Count }); return new(journal, completed.ToArray());
        }
        catch (Exception e)
        {
            Record(new { State = e is OperationCanceledException ? "Canceled" : "Stopped", Completed = completed.Count, Error = e.GetType().Name });
            throw new IOException("Operation stopped. Inspect both paths and the recovery journal: " + journal, e);
        }
    }
    public static FileMove[] UndoPlan(IEnumerable<FileMove> completed) => completed.Reverse().Select(m => new FileMove(m.Destination, m.Source, m.Bytes, m.Sha256)).ToArray();
    private static void SyncDirectory(string path)
    {
        if (!OperatingSystem.IsLinux()) return;
        int descriptor = open(path, 0x10000 | 0x80000); // O_DIRECTORY | O_CLOEXEC, read only
        if (descriptor < 0) throw new IOException("Could not open the operation directory for durable publication.");
        try { if (fsync(descriptor) != 0) throw new IOException("Directory synchronization failed; inspect the recovery journal and both paths."); }
        finally { close(descriptor); }
    }
    [DllImport("libc", SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int fsync(int descriptor);
    [DllImport("libc", SetLastError = true)] private static extern int close(int descriptor);
}
