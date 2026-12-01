using System.Security.Cryptography;
using System.Text.Json;
using FishTank.Linux.Core;
using Shoal.Utilities.Core;

namespace Aquarium.Linux.Core;

public sealed record SuiteRecord(string App, string File, string Stored, int Bytes, string Sha256);
public sealed record SuiteManifest(int Version, DateTimeOffset CreatedUtc, SuiteRecord[] Records);
public static class SuiteRecords
{
    public static string ProfileFolder(string package) => Suite.Apps.SingleOrDefault(a => a.Package == package)?.Name switch
    {
        "Aquarium" => "AquariumLinux", "FishTank" => "FishTankLinux", "Device Inventory" => "AquariumDeviceInventory",
        "Workspace Launcher" => "AquariumWorkspaceLauncher", "File Organizer" => "AquariumFileOrganizer", "FishBowl" => "FishBowl", "FishNet" => "FishNet",
        _ => throw new InvalidDataException("Choose a fixed native suite application.")
    };
    public static System.Diagnostics.ProcessStartInfo ReviewLaunch(string package, string root)
    {
        var app = Suite.Apps.SingleOrDefault(a => a.Package == package) ?? throw new InvalidDataException("Choose a fixed native suite application.");
        root = Path.GetFullPath(root); Paths.RefuseLinks(root); string folder = ProfileFolder(package);
        if (!Files[folder].Any(file => File.Exists(Path.Combine(root, folder, file)))) throw new IOException("No known recovered records are available for this app.");
        foreach (var file in Files[folder]) { string path = Path.Combine(root, folder, file); Paths.RefuseLinks(path); if (File.Exists(path)) Paths.Regular(path); }
        var start = new System.Diagnostics.ProcessStartInfo(app.Executable) { UseShellExecute = false };
        start.Environment["XDG_DATA_HOME"] = root;
        start.Environment["FISHNET_DATA_ROOT"] = Path.Combine(root, "FishNet");
        return start;
    }
    // Only known Linux records, never recursive profile sweeps or external paths.
    public static readonly IReadOnlyDictionary<string, string[]> Files = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["AquariumLinux"] = ["preferences-v1.json", "appearance-undo-v1.json", "activity-v1.json", "corner-v1.json", "recovery-profiles-v1.json"],
        ["FishBowl"] = ["library.json", "window-layout.json", "linux-integrations.json", "Launcher/corner-v1.json", "Launcher/character-v1.json"],
        ["FishNet"] = ["media-v1.json", "playlists-v1.json", "radio-v1.json", "settings-v1.json", "watches-v1.json", "activity-v1.json", "albums-v1.json", "feeds-v1.json", "episodes-v1.json", "conversion-v1.json", "links-v1.json", "corner-v1.json"],
        ["FishTankLinux"] = ["corner-v1.json"],
        ["AquariumDeviceInventory"] = ["inventory-v1.json", "corner-v1.json"],
        ["AquariumWorkspaceLauncher"] = ["workspaces-v1.json", "corner-v1.json"],
        ["AquariumFileOrganizer"] = ["bookmarks-v1.json", "corner-v1.json"]
    };
    private static void Allowed(string app, string file)
    { if (app == null || file == null || !Files.TryGetValue(app, out var names) || !names.Contains(file, StringComparer.Ordinal)) throw new InvalidDataException("Unsupported managed Linux record."); }
    private static void Validate(SuiteManifest manifest)
    {
        if (manifest.Version != 1 || manifest.CreatedUtc.Offset != TimeSpan.Zero || manifest.Records is not { Length: > 0 and <= 100 } || manifest.Records.Sum(r => (long)(r?.Bytes ?? 0)) > 64L * 1024 * 1024)
            throw new InvalidDataException("Unsupported suite recovery manifest.");
        var keys = new HashSet<string>(StringComparer.Ordinal); var stored = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in manifest.Records)
        {
            if (r == null) throw new InvalidDataException("Null recovery record."); Allowed(r.App, r.File);
            if (!keys.Add(r.App + "/" + r.File) || r.Stored is not { Length: 12 } || !stored.Add(r.Stored) || !r.Stored.EndsWith(".aqr", StringComparison.Ordinal) || !r.Stored[..8].All(char.IsAsciiDigit) ||
                r.Bytes is < 1 or > LocalFiles.MaximumRecordBytes || r.Sha256 is not { Length: 64 } || !r.Sha256.All(char.IsAsciiHexDigit)) throw new InvalidDataException("Invalid suite recovery record identity.");
        }
    }
    public static SuiteManifest Capture(string dataRoot, string destination, string password, CancellationToken token = default)
    {
        dataRoot = Path.GetFullPath(dataRoot); Paths.RefuseLinks(dataRoot); destination = NewDirectory(destination);
        string stage = Stage(destination); var records = new List<SuiteRecord>();
        try
        {
            foreach (var app in Files)
                foreach (string file in app.Value)
                {
                    token.ThrowIfCancellationRequested(); string source = Path.Combine(dataRoot, app.Key, file); Paths.RefuseLinks(source);
                    if (!File.Exists(source)) continue;
                    if (records.Count >= 100 || new FileInfo(Paths.Regular(source)).Length + records.Sum(r => (long)r.Bytes) > 64L * 1024 * 1024) throw new IOException("Selected suite records exceed 64 MiB.");
                    string stored = records.Count.ToString("D8") + ".aqr"; var info = Recovery.Create(source, Path.Combine(stage, stored), password, token);
                    records.Add(new(app.Key, file, stored, info.Bytes, info.Sha256));
                }
            var manifest = new SuiteManifest(1, DateTimeOffset.UtcNow, records.ToArray()); Validate(manifest);
            string plain = Path.Combine(stage, "manifest.json");
            try { HubFiles.WriteNew(plain, JsonSerializer.SerializeToUtf8Bytes(manifest)); Recovery.Create(plain, Path.Combine(stage, "manifest.aqr"), password, token); }
            finally { if (File.Exists(plain)) File.Delete(plain); }
            token.ThrowIfCancellationRequested(); Paths.RefuseLinks(destination); Directory.Move(stage, destination); return manifest;
        }
        finally { Cleanup(stage); }
    }
    public static SuiteManifest Restore(string backupDirectory, string destination, string password, CancellationToken token = default)
    {
        backupDirectory = Path.GetFullPath(backupDirectory); Paths.RefuseLinks(backupDirectory); destination = NewDirectory(destination);
        string stage = Stage(destination); string manifestPath = Path.Combine(stage, "manifest.json");
        try
        {
            Recovery.Restore(Path.Combine(backupDirectory, "manifest.aqr"), manifestPath, password, token);
            var options = new JsonSerializerOptions { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
            byte[] raw = HubFiles.Read(manifestPath, 64 * 1024); SuiteManifest manifest;
            try { HubFiles.UniqueJson(raw); manifest = JsonSerializer.Deserialize<SuiteManifest>(raw, options) ?? throw new InvalidDataException("Missing suite recovery manifest."); }
            finally { CryptographicOperations.ZeroMemory(raw); File.Delete(manifestPath); }
            Validate(manifest);
            foreach (var record in manifest.Records)
            {
                token.ThrowIfCancellationRequested(); string folder = Path.Combine(stage, record.App); Directory.CreateDirectory(folder); if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                string target = Path.Combine(folder, record.File.Replace('/', Path.DirectorySeparatorChar));
                string parent = Path.GetDirectoryName(target)!;
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(parent); else Directory.CreateDirectory(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                var info = Recovery.Restore(Path.Combine(backupDirectory, record.Stored), target, password, token);
                if (info.Bytes != record.Bytes || info.Sha256 != record.Sha256 || info.Name != Path.GetFileName(target)) throw new InvalidDataException("Recovery record differs from the authenticated manifest.");
            }
            token.ThrowIfCancellationRequested(); Paths.RefuseLinks(destination); Directory.Move(stage, destination); return manifest;
        }
        finally { Cleanup(stage); }
    }
    private static string NewDirectory(string path)
    {
        path = Path.GetFullPath(path); Paths.RefuseLinks(path);
        if (Directory.Exists(path) || File.Exists(path)) throw new IOException("Choose a new directory name; existing directories are preserved.");
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new IOException("Choose an existing parent folder."); return path;
    }
    private static string Stage(string destination)
    {
        string path = destination + "." + Guid.NewGuid().ToString("N") + ".stage";
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path); else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); return path;
    }
    private static void Cleanup(string stage)
    {
        if (!Directory.Exists(stage)) return;
        // Only own generated files/directories. No recursive deletion or traversal of replacement links.
        Paths.RefuseLinks(stage);
        foreach (var file in Directory.EnumerateFiles(stage))
        {
            string name = Path.GetFileName(file);
            if (name is not ("manifest.json" or "manifest.aqr") && !(name.Length == 12 && name.EndsWith(".aqr", StringComparison.Ordinal) && name[..8].All(char.IsAsciiDigit))) throw new IOException("Unexpected staging content was preserved for review.");
            Paths.Regular(file); File.Delete(file);
        }
        foreach (var directory in Directory.EnumerateDirectories(stage))
        {
            Paths.RefuseLinks(directory);
            if (!Files.TryGetValue(Path.GetFileName(directory), out var allowed)) throw new IOException("Unexpected staging directory was preserved for review.");
            ClearRecords(directory, "", allowed);
        }
        Directory.Delete(stage, false);
    }
    private static void ClearRecords(string directory, string relative, string[] allowed)
    {
        Paths.RefuseLinks(directory);
        foreach (string file in Directory.EnumerateFiles(directory))
        { if (!allowed.Contains(relative + Path.GetFileName(file), StringComparer.Ordinal)) throw new IOException("Unexpected staged record was preserved for review."); Paths.Regular(file); File.Delete(file); }
        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            Paths.RefuseLinks(child); string prefix = relative + Path.GetFileName(child) + "/";
            if (!allowed.Any(p => p.StartsWith(prefix, StringComparison.Ordinal))) throw new IOException("Unexpected staging directory was preserved for review.");
            ClearRecords(child, prefix, allowed);
        }
        Directory.Delete(directory, false);
    }
}
