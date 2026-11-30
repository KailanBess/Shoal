using System.Text.Json;
using System.Text.Json.Serialization;

namespace FishNet.Linux.Core;
public sealed record WatchRecord(string Path)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(WatchRecord w) => w.Path != null && w.Path.Length <= 4096 && System.IO.Path.IsPathFullyQualified(w.Path);
}
public sealed record ActivityRecord(string Id, string Code, string Level, DateTimeOffset RecordedAtUtc, string AppVersion) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(ActivityRecord a) => Guid.TryParseExact(a.Id, "N", out _) && a.Code != null && System.Text.RegularExpressions.Regex.IsMatch(a.Code, "^[a-z0-9-]{1,64}$") &&
        a.Level is "Info" or "Warning" or "Error" && a.AppVersion != null && a.AppVersion.Length <= 32;
}
