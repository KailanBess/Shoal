using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shoal.Utilities.Core;

namespace FishNet.Linux.Core;
public interface IIdentifiedRecord { string Id { get; } }

public sealed record MediaRecord(string Id, string Path, string Name, string Kind, DateTimeOffset? LastPlayed = null, double Position = 0, string Album = "") : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(MediaRecord m) => Guid.TryParseExact(m.Id, "N", out _) && m.Path != null && System.IO.Path.IsPathFullyQualified(m.Path) && m.Path.Length <= 4096 && !string.IsNullOrWhiteSpace(m.Name) && m.Name.Length <= 512 &&
        m.Kind is "Music" or "Videos" or "Photos" or "Documents" && MediaFiles.Kind(m.Path) == m.Kind && double.IsFinite(m.Position) && m.Position is >= 0 and <= 864000 && m.Album != null && m.Album.Length <= 100;
}
public sealed record PlaylistRecord(string Id, string Name, string[] Tracks, string NameContains = "", string Folder = "", string History = "Any", bool Smart = false) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(PlaylistRecord p) => Guid.TryParseExact(p.Id, "N", out _) && !string.IsNullOrWhiteSpace(p.Name) && p.Name.Length <= 100 && p.Tracks != null && p.Tracks.Length <= 10000 &&
        p.Tracks.All(t => t != null && t.Length <= 4096 && Path.IsPathFullyQualified(t)) && p.NameContains != null && p.NameContains.Length <= 100 && p.Folder != null && (p.Folder.Length == 0 || Path.IsPathFullyQualified(p.Folder)) && p.History is "Any" or "Played" or "Unplayed" && (!p.Smart || p.Tracks.Length == 0);
    public string[] Resolve(IEnumerable<MediaRecord> library) => !Smart ? Tracks.ToArray() : library.Where(m => m.Kind == "Music" && m.Name.Contains(NameContains, StringComparison.OrdinalIgnoreCase) &&
        (Folder.Length == 0 || m.Path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Folder)) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) &&
        (History == "Any" || m.LastPlayed.HasValue == (History == "Played"))).Select(m => m.Path).ToArray();
}
public sealed record RadioRecord(string Id, string Name, string Url) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(RadioRecord r)
    { try { _ = MediaFiles.Https(r.Url); return Guid.TryParseExact(r.Id, "N", out _) && !string.IsNullOrWhiteSpace(r.Name) && r.Name.Length <= 100; } catch (InvalidDataException) { return false; } }
}
public sealed record PlayerSettings(string Accent = "Mint", string Background = "Ocean", bool Compact = false, double Volume = 70, double Speed = 1, string Output = "auto", bool Repeat = false, string[]? Queue = null, int QueueIndex = -1)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(PlayerSettings s) => s.Accent is "Mint" or "Blue" or "Coral" && s.Background is "Ocean" or "Midnight" or "Slate" && double.IsFinite(s.Volume) && s.Volume is >= 0 and <= 100 &&
        double.IsFinite(s.Speed) && s.Speed is >= 0.25 and <= 3 && s.Output != null && s.Output.Length <= 1024 && s.Queue is { Length: <= 10000 } && s.Queue.All(t => t != null && t.Length <= 4096 && Path.IsPathFullyQualified(t)) && s.QueueIndex >= -1 && s.QueueIndex < s.Queue.Length;
}
public sealed record ImportResult(string[] Paths, string[] Skipped, bool Complete);
public static class MediaFiles
{
    private static readonly string[] Audio = [".mp3", ".m4a", ".wav", ".flac", ".wma", ".aac", ".ogg", ".opus"];
    private static readonly string[] Video = [".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".wmv", ".mpeg", ".mpg"];
    private static readonly string[] Photos = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".heic"];
    public static string? Kind(string path)
    { string e = Path.GetExtension(path).ToLowerInvariant(); return Audio.Contains(e) ? "Music" : Video.Contains(e) ? "Videos" : Photos.Contains(e) ? "Photos" : e == ".pdf" ? "Documents" : null; }
    public static Uri Https(string value)
    {
        if (value == null || value.Length > 2048 || value.Any(char.IsControl) || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || string.IsNullOrEmpty(uri.Host))
            throw new InvalidDataException("Enter an HTTPS address without embedded credentials or a fragment.");
        return uri;
    }
    public static ImportResult Scan(string root, CancellationToken token = default)
    {
        root = Path.GetFullPath(root); Paths.RefuseLinks(root); if (!Directory.Exists(root)) throw new DirectoryNotFoundException();
        var pending = new Stack<string>(); pending.Push(root); var found = new List<string>(); var skipped = new List<string>(); int entries = 0, folders = 0;
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested(); string folder = pending.Pop(); if (++folders > 1000) return new(found.ToArray(), skipped.Append("Folder limit reached.").ToArray(), false);
            try
            {
                foreach (string item in Directory.EnumerateFileSystemEntries(folder))
                {
                    token.ThrowIfCancellationRequested(); if (++entries > 20000 || found.Count >= 10000) return new(found.ToArray(), skipped.Append("Entry limit reached.").ToArray(), false);
                    try
                    {
                        var attributes = File.GetAttributes(item);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) { skipped.Add(item + " — linked entry"); continue; }
                        if ((attributes & FileAttributes.Directory) != 0) pending.Push(item);
                        else if (Kind(item) != null) { Paths.Regular(item); found.Add(item); }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped.Add(item + " — unavailable"); }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped.Add(folder + " — unavailable"); }
        }
        return new(found.ToArray(), skipped.ToArray(), skipped.Count == 0);
    }
    public static string[] ReadM3u(string file)
    {
        Paths.Regular(file); if (new FileInfo(file).Length > 2 * 1024 * 1024) throw new InvalidDataException("Playlist exceeds 2 MiB.");
        string contents = File.ReadAllText(file, new UTF8Encoding(false, true)); var tracks = new List<string>();
        foreach (string raw in contents.Split('\n'))
        {
            string line = raw.Trim().TrimStart('\uFEFF'); if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.Length > 4096 || line.Contains("://") || line.Contains('\0')) throw new InvalidDataException("Only local audio file paths are supported in playlist exchange.");
            string path = Path.GetFullPath(line, Path.GetDirectoryName(Path.GetFullPath(file))!);
            if (Kind(path) != "Music") throw new InvalidDataException("Playlist exchange supports local audio paths only.");
            tracks.Add(path); if (tracks.Count > 10000) throw new InvalidDataException("Playlist track limit reached.");
        }
        return tracks.ToArray();
    }
    public static async Task ExportNew(string path, byte[] bytes, IEnumerable<string> protectedRoots, CancellationToken token)
    {
        path = Path.GetFullPath(path); Paths.RefuseLinks(path);
        if (bytes.Length > 32 * 1024 * 1024 || protectedRoots.Any(r => path == Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)) || path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)) + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new IOException("Choose an export outside program/profile folders within the supported size.");
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException("Choose a new output file; existing files are preserved.");
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, ".fishnet-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite); await output.WriteAsync(bytes, token); await output.FlushAsync(token); output.Flush(true); }
            token.ThrowIfCancellationRequested(); Paths.RefuseLinks(path); File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
