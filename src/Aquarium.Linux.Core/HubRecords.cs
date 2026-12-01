using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shoal.Utilities.Core;

namespace Aquarium.Linux.Core;

public sealed record HubPreferences(string Background = "Ocean", string Accent = "Mint", bool Compact = false, string[]? Favorites = null)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(HubPreferences p) => p.Background is "Ocean" or "Midnight" or "Slate" && p.Accent is "Mint" or "Blue" or "Coral" &&
        p.Favorites is { Length: <= 7 } && p.Favorites.All(id => Suite.Apps.Any(a => a.Package == id)) && p.Favorites.Distinct(StringComparer.Ordinal).Count() == p.Favorites.Length;
}
public sealed record AppearanceUndo(string Background, string Accent, bool Compact)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(AppearanceUndo p) => HubPreferences.Valid(new(p.Background, p.Accent, p.Compact, []));
}
public sealed record RecoveryProfile(string Name, string Root)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(RecoveryProfile p) => p.Name is { Length: > 0 and <= 150 } && !p.Name.Any(char.IsControl) && p.Root is { Length: > 0 and <= 4096 } && !p.Root.Any(char.IsControl) && Path.IsPathFullyQualified(p.Root);
}
public sealed record HubActivity(DateTimeOffset At, string Code)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    private static readonly string[] Codes = ["app-opened", "packages-checked", "updates-checked", "app-launched", "preferences-saved", "backup-created", "backup-restored", "offline-reviewed", "operation-failed"];
    public static bool Valid(HubActivity a) => a.At.Offset == TimeSpan.Zero && a.At >= DateTimeOffset.UnixEpoch && Codes.Contains(a.Code, StringComparer.Ordinal);
}
public sealed record OfflinePackage(string Package, string Version, string Path, string Sha256, long Bytes);

public static class HubFiles
{
    public static void UniqueJson(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
        void Walk(JsonElement item)
        {
            if (item.ValueKind == JsonValueKind.Object)
            { var seen = new HashSet<string>(StringComparer.Ordinal); foreach (var property in item.EnumerateObject()) { if (!seen.Add(property.Name)) throw new InvalidDataException("Duplicate JSON fields are unsupported."); Walk(property.Value); } }
            else if (item.ValueKind == JsonValueKind.Array) foreach (var child in item.EnumerateArray()) Walk(child);
        }
        Walk(document.RootElement);
    }
    public static byte[] Read(string path, int limit = 8 * 1024 * 1024)
    {
        using var stream = new FileStream(Paths.Regular(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > limit) throw new IOException("File exceeds this operation's size limit.");
        using var output = new MemoryStream(); var buffer = new byte[8192]; int count;
        while ((count = stream.Read(buffer)) != 0) { if (output.Length + count > limit) throw new IOException("File grew beyond the size limit."); output.Write(buffer, 0, count); }
        return output.ToArray();
    }
    public static void WriteNew(string path, byte[] bytes)
    {
        path = Path.GetFullPath(path); Paths.RefuseLinks(path);
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException("Choose a new file; existing content is preserved.");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite); stream.Write(bytes); stream.Flush(true); }
            Paths.RefuseLinks(path); File.Move(temporary, path, false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    // Exports project onto a fixed, typed schema. Unknown stored fields never become diagnostics.
    public static byte[] Support(IEnumerable<KeyValuePair<string, PackageObservation>> packages, IEnumerable<HubActivity> activity)
    {
        var rows = packages.Where(p => Suite.Apps.Any(a => a.Package == p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new { Package = p.Key, State = Enum.IsDefined(p.Value.State) ? p.Value.State.ToString() : "Unknown", Version = SafeVersion(p.Value.Version) }).ToArray();
        return JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, App = "Aquarium Linux", GeneratedUtc = DateTimeOffset.UtcNow,
            Packages = rows, Activity = activity.Where(HubActivity.Valid).TakeLast(500).Select(a => new { a.At, a.Code }).ToArray() }, new JsonSerializerOptions { WriteIndented = true });
    }
    private static string? SafeVersion(string? value) => value is { Length: <= 96 } && value.All(c => char.IsAsciiLetterOrDigit(c) || "+_.:~-".Contains(c)) ? value : null;
}

public static class OfflinePackages
{
    public static async Task<OfflinePackage> Review(string path, CancellationToken token)
    {
        path = Paths.Regular(path);
        if (!path.EndsWith(".pkg.tar.zst", StringComparison.Ordinal) || new FileInfo(path).Length is <= 0 or > 2L * 1024 * 1024 * 1024)
            throw new IOException("Choose a Linux .pkg.tar.zst package up to 2 GiB.");
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Native archive review requires pacman on Linux.");
        string hash = await Hash(path, token); long bytes = new FileInfo(path).Length;
        var result = await PackageObservations.RunAsync("/usr/bin/pacman", ["--color", "never", "--config", "/etc/aquarium/pacman-query.conf", "-Qp", "--", path], 4096, TimeSpan.FromSeconds(30), token);
        var fields = result.Output.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (result.Code != 0 || !string.IsNullOrWhiteSpace(result.Error) || fields.Length != 2 || !Suite.Apps.Any(a => a.Package == fields[0]))
            throw new IOException("This archive was not recognized as one of the seven native suite packages.");
        var observed = PackageObservations.ParsePackage(fields[0], 0, result.Output, "");
        if (observed.State != Availability.Installed || observed.Version == null || hash != await Hash(path, token)) throw new IOException("Package metadata is unsupported or the file changed during review.");
        return new(fields[0], observed.Version, path, hash, bytes);
    }
    public static async Task Verify(OfflinePackage reviewed, CancellationToken token)
    {
        if (!Suite.Apps.Any(a => a.Package == reviewed.Package) || new FileInfo(Paths.Regular(reviewed.Path)).Length != reviewed.Bytes || await Hash(reviewed.Path, token) != reviewed.Sha256)
            throw new IOException("The reviewed package changed. Review it again.");
    }
    private static async Task<string> Hash(string path, CancellationToken token)
    {
        using var file = new FileStream(Paths.Regular(path), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, token));
    }
}
