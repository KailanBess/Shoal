using Shoal.Utilities.Core;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FishNet.Linux.Core;

public sealed record MediaPathChange(string Previous, string Replacement);
public sealed record ProfileRepairPlan(Dictionary<string, byte[]> Before, Dictionary<string, byte[]> After, MediaPathChange[] Changes);
public sealed record RepairEntry(string Name, string Before, string After)
{ [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; } }
public sealed class RepairMarker
{
    [JsonRequired] public int Version { get; set; } = 1;
    [JsonRequired] public string Id { get; set; } = "";
    [JsonRequired] public string State { get; set; } = "Prepared";
    [JsonRequired] public RepairEntry[] Files { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
public static class ProfileRepair
{
    private static readonly string[] Names = ["media-v1.json", "playlists-v1.json", "settings-v1.json", "watches-v1.json", "episodes-v1.json"];
    public static bool Affected(string file) => Names.Contains(file, StringComparer.Ordinal);
    private static string Recovery(string root) => Path.Combine(Path.GetFullPath(root), "RecordRepairs");
    public static bool Pending(string root)
    {
        try { Paths.RefuseLinks(Recovery(root)); }
        catch (IOException) { return true; }
        string path = Path.Combine(Recovery(root), "active.json"); return File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget != null;
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] Read(string path, int maximum = 8 * 1024 * 1024)
    {
        using var input = new FileStream(Paths.Regular(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > maximum) throw new IOException("Record recovery input exceeds its size limit.");
        using var result = new MemoryStream(); var buffer = new byte[8192]; int count;
        while ((count = input.Read(buffer)) != 0) { if (result.Length + count > maximum) throw new IOException("Record recovery input grew beyond its limit."); result.Write(buffer, 0, count); }
        return result.ToArray();
    }
    private static void Unique(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        { var seen = new HashSet<string>(StringComparer.Ordinal); foreach (var property in node.EnumerateObject()) { if (!seen.Add(property.Name)) throw new InvalidDataException("Duplicate recovery fields are unsupported."); Unique(property.Value); } }
        else if (node.ValueKind == JsonValueKind.Array) foreach (var child in node.EnumerateArray()) Unique(child);
    }
    private static JsonObject Document(byte[] bytes)
    {
        using (var parsed = JsonDocument.Parse(bytes)) Unique(parsed.RootElement);
        var root = JsonNode.Parse(bytes) as JsonObject ?? throw new InvalidDataException("Record document must be an object.");
        if (root["Version"] is not JsonValue version || !version.TryGetValue<int>(out int number) || number != 1 || root["Records"] is not JsonArray records || records.Count > 10000 || records.Any(r => r is not JsonObject)) throw new InvalidDataException("Unsupported record document; original bytes were preserved.");
        return root;
    }
    private static IEnumerable<JsonObject> Records(JsonObject root) => ((JsonArray)root["Records"]!).OfType<JsonObject>();
    private static void Validate<T>(byte[] bytes, Func<T, bool> valid, int maximum)
    {
        var data = JsonSerializer.Deserialize<RecordDocument<T>>(bytes) ?? throw new InvalidDataException("Invalid record file.");
        if (data.Version != 1 || data.Records == null || data.Records.Count > maximum || data.Records.Any(r => r == null || !valid(r))) throw new InvalidDataException("Invalid records were preserved; repair does not reinterpret unsupported data.");
        var ids = data.Records.OfType<IIdentifiedRecord>().ToArray(); if (ids.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != ids.Length) throw new InvalidDataException("Duplicate record identities are unsupported.");
    }
    private static void Validate(string name, byte[] bytes)
    {
        switch (name)
        {
            case "media-v1.json": Validate<MediaRecord>(bytes, MediaRecord.Valid, 10000); break;
            case "playlists-v1.json": Validate<PlaylistRecord>(bytes, PlaylistRecord.Valid, 200); break;
            case "settings-v1.json": Validate<PlayerSettings>(bytes, PlayerSettings.Valid, 1); break;
            case "watches-v1.json": Validate<WatchRecord>(bytes, WatchRecord.Valid, 20); break;
            case "episodes-v1.json": Validate<PodcastEpisode>(bytes, PodcastEpisode.Valid, 10000); break;
        }
    }
    private static IEnumerable<string> References(string name, JsonObject root)
    {
        foreach (var record in Records(root))
        {
            string field = name == "episodes-v1.json" ? "LocalPath" : "Path";
            if (name is "media-v1.json" or "watches-v1.json" or "episodes-v1.json")
            { if (record[field] is JsonValue value && value.TryGetValue<string>(out var path)) yield return path; }
            else if (name == "playlists-v1.json")
            {
                if (record["Tracks"] is JsonArray tracks) foreach (var value in tracks.OfType<JsonValue>()) if (value.TryGetValue<string>(out var path)) yield return path;
                if (record["Folder"] is JsonValue folder && folder.TryGetValue<string>(out var pathFolder) && pathFolder.Length > 0) yield return pathFolder;
            }
            else if (name == "settings-v1.json" && record["Queue"] is JsonArray queue)
                foreach (var value in queue.OfType<JsonValue>()) if (value.TryGetValue<string>(out var path)) yield return path;
        }
    }
    private static IEnumerable<string> FileReferences(string name, JsonObject root)
    {
        if (name == "watches-v1.json") yield break;
        if (name != "playlists-v1.json") { foreach (string path in References(name, root)) yield return path; yield break; }
        foreach (var record in Records(root))
            if (record["Tracks"] is JsonArray tracks) foreach (var value in tracks.OfType<JsonValue>()) if (value.TryGetValue<string>(out var path)) yield return path;
    }
    public static ProfileRepairPlan Prepare(string profile, string previous, string replacement)
    {
        if (Pending(profile)) throw new IOException("Review the interrupted record repair before preparing another.");
        if (!Path.IsPathFullyQualified(previous) || !Path.IsPathFullyQualified(replacement)) throw new IOException("Use absolute Linux folder paths for record repair.");
        previous = Path.TrimEndingDirectorySeparator(Path.GetFullPath(previous)); replacement = Path.TrimEndingDirectorySeparator(Path.GetFullPath(replacement));
        Paths.RefuseLinks(replacement); if (!Directory.Exists(replacement) || previous == replacement) throw new IOException("Choose a different existing replacement folder.");
        var before = new Dictionary<string, byte[]>(StringComparer.Ordinal); var documents = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (string name in Names)
        { string path = Path.Combine(profile, name); if (!File.Exists(path)) continue; var bytes = Read(path); var document = Document(bytes); Validate(name, bytes); before.Add(name, bytes); documents.Add(name, document); }
        var known = documents.SelectMany(p => References(p.Key, p.Value)).Distinct(StringComparer.Ordinal).ToArray();
        var knownFiles = documents.SelectMany(p => FileReferences(p.Key, p.Value)).ToHashSet(StringComparer.Ordinal);
        var changes = new Dictionary<string, string>(StringComparer.Ordinal); string prefix = previous + Path.DirectorySeparatorChar;
        foreach (string source in known)
        {
            if (!Path.IsPathFullyQualified(source) || File.Exists(source) || Directory.Exists(source) || !(source == previous || source.StartsWith(prefix, StringComparison.Ordinal))) continue;
            string target = Path.GetFullPath(Path.Combine(replacement, Path.GetRelativePath(previous, source)));
            if (target != replacement && !target.StartsWith(replacement + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new IOException("Unsafe replacement mapping.");
            if (knownFiles.Contains(source) ? !File.Exists(target) : !Directory.Exists(target)) continue; Paths.RefuseLinks(target);
            if (knownFiles.Contains(source)) Paths.Regular(target);
            if (known.Contains(target, StringComparer.Ordinal) || changes.Values.Contains(target, StringComparer.Ordinal)) throw new IOException("A replacement already belongs to another record; repair that reference individually.");
            changes.Add(source, target);
        }
        var after = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var pair in documents)
        {
            bool changed = false;
            foreach (var record in Records(pair.Value))
            {
                void Field(string key)
                { if (record[key] is JsonValue value && value.TryGetValue<string>(out var old) && changes.TryGetValue(old, out var next)) { record[key] = next; changed = true; } }
                void Array(string key)
                { if (record[key] is JsonArray values) for (int i = 0; i < values.Count; i++) if (values[i] is JsonValue value && value.TryGetValue<string>(out var old) && changes.TryGetValue(old, out var next)) { values[i] = next; changed = true; } }
                switch (pair.Key)
                {
                    case "media-v1.json": case "watches-v1.json": Field("Path"); break;
                    case "episodes-v1.json": Field("LocalPath"); break;
                    case "playlists-v1.json": Array("Tracks"); Field("Folder"); break;
                    case "settings-v1.json": Array("Queue"); break;
                }
            }
            if (changed)
            { var bytes = JsonSerializer.SerializeToUtf8Bytes(pair.Value, new JsonSerializerOptions { WriteIndented = true }); if (bytes.Length > 8 * 1024 * 1024) throw new IOException("Repaired records exceed size bounds."); after.Add(pair.Key, bytes); }
        }
        return new(before, after, changes.Select(p => new MediaPathChange(p.Key, p.Value)).ToArray());
    }
    private static void WriteNew(string path, byte[] bytes)
    {
        Paths.RefuseLinks(path); using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); file.Write(bytes); file.Flush(true);
    }
    private static void Atomic(string path, byte[] bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { WriteNew(temporary, bytes); Paths.RefuseLinks(path); File.Move(temporary, path, true); Sync(Path.GetDirectoryName(path)!); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static void Mark(string root, RepairMarker marker)
    { var bytes = JsonSerializer.SerializeToUtf8Bytes(marker); if (bytes.Length > 65536) throw new IOException("Recovery marker exceeds supported size."); Atomic(Path.Combine(Recovery(root), "active.json"), bytes); }
    private static RepairMarker Active(string root)
    {
        var bytes = Read(Path.Combine(Recovery(root), "active.json"), 65536); using (var json = JsonDocument.Parse(bytes)) Unique(json.RootElement);
        var marker = JsonSerializer.Deserialize<RepairMarker>(bytes) ?? throw new InvalidDataException("Invalid recovery marker.");
        bool ValidHash(string value) => value != null && System.Text.RegularExpressions.Regex.IsMatch(value, "^[A-F0-9]{64}$");
        if (marker.Version != 1 || !Guid.TryParseExact(marker.Id, "N", out _) || marker.State is not ("Prepared" or "Applying" or "NeedsReview" or "Complete" or "RolledBack") || marker.Files is not { Length: > 0 and <= 5 } || marker.Files.Any(f => f == null || !Affected(f.Name) || !ValidHash(f.Before) || !ValidHash(f.After)) || marker.Files.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != marker.Files.Length) throw new InvalidDataException("Unsupported recovery marker; do not overwrite it.");
        return marker;
    }
    private static void Finish(string root, RepairMarker marker, string state)
    {
        marker.State = state; Mark(root, marker);
        Atomic(Path.Combine(Recovery(root), marker.Id, "manifest.json"), JsonSerializer.SerializeToUtf8Bytes(marker));
        File.Delete(Path.Combine(Recovery(root), "active.json")); Sync(Recovery(root));
    }
    public static string Apply(string profile, ProfileRepairPlan plan, Action<int>? afterPublish = null)
    {
        if (Pending(profile) || plan.Before.Count > 5 || plan.After.Count is < 1 or > 5 || plan.After.Any(p => !Affected(p.Key) || !plan.Before.ContainsKey(p.Key) || p.Value.Length > 8 * 1024 * 1024)) throw new IOException("No supported reviewed repair is available.");
        foreach (var pair in plan.After) { _ = Document(pair.Value); Validate(pair.Key, pair.Value); }
        foreach (var before in plan.Before) if (!Affected(before.Key) || Hash(Read(Path.Combine(profile, before.Key))) != Hash(before.Value)) throw new IOException("Records changed after preview; review a fresh plan.");
        string id = Guid.NewGuid().ToString("N"), recovery = Recovery(profile), backup = Path.Combine(recovery, id);
        Paths.RefuseLinks(backup);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(backup); else Directory.CreateDirectory(backup, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Sync(profile); Sync(recovery);
        foreach (string name in plan.After.Keys) WriteNew(Path.Combine(backup, name), plan.Before[name]); Sync(backup);
        var marker = new RepairMarker { Id = id, Files = plan.After.Select(p => new RepairEntry(p.Key, Hash(plan.Before[p.Key]), Hash(p.Value))).ToArray() }; Mark(profile, marker);
        try
        {
            marker.State = "Applying"; Mark(profile, marker); int published = 0;
            foreach (var pair in plan.After)
            {
                if (Hash(Read(Path.Combine(profile, pair.Key))) != Hash(plan.Before[pair.Key])) throw new IOException("A record changed during publication.");
                Atomic(Path.Combine(profile, pair.Key), pair.Value); afterPublish?.Invoke(++published);
            }
            Finish(profile, marker, "Complete"); return backup;
        }
        catch (Exception failure)
        {
            try { Recover(profile); }
            catch (Exception rollback) { marker.State = "NeedsReview"; Mark(profile, marker); throw new IOException("Record repair stopped; review the retained original backups before editing. " + backup, new AggregateException(failure, rollback)); }
            throw new IOException("Record repair stopped and original records were restored. Backups: " + backup, failure);
        }
    }
    public static string ReviewPending(string profile)
    {
        if (!Pending(profile)) return "No interrupted repair is recorded.";
        var marker = Active(profile); return $"State: {marker.State}\nOriginal record backups: {Path.Combine(Recovery(profile), marker.Id)}\n" + string.Join("\n", marker.Files.Select(f => f.Name)) + "\nThese are app records, not media-file backups. Restore refuses unrecognized intervening edits.";
    }
    public static void Recover(string profile)
    {
        var marker = Active(profile); var originals = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in marker.Files)
        {
            string path = Path.Combine(profile, entry.Name); string current = Hash(Read(path));
            if (current != entry.Before && current != entry.After) throw new IOException("A record contains an intervening edit. Preserve it and review originals manually: " + path);
            var bytes = Read(Path.Combine(Recovery(profile), marker.Id, entry.Name)); if (Hash(bytes) != entry.Before) throw new IOException("Original backup hash mismatch."); originals.Add(entry.Name, bytes);
        }
        foreach (var pair in originals)
        {
            var entry = marker.Files.Single(f => f.Name == pair.Key); string current = Hash(Read(Path.Combine(profile, pair.Key)));
            if (current != entry.Before && current != entry.After) throw new IOException("A record changed during recovery; original backups were retained.");
            Atomic(Path.Combine(profile, pair.Key), pair.Value);
        }
        Finish(profile, marker, "RolledBack");
    }
    private static void Sync(string path)
    {
        if (!OperatingSystem.IsLinux()) return; Paths.RefuseLinks(path); int descriptor = open(path, 0x10000 | 0x80000);
        if (descriptor < 0) throw new IOException("Could not open record directory for durable publication.");
        try { if (fsync(descriptor) != 0) throw new IOException("Record directory synchronization failed."); } finally { close(descriptor); }
    }
    [DllImport("libc", SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int fsync(int descriptor);
    [DllImport("libc", SetLastError = true)] private static extern int close(int descriptor);
}
