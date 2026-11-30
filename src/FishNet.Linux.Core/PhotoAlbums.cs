using System.Text.Json;
using System.Text.Json.Serialization;

namespace FishNet.Linux.Core;
public sealed record PhotoAlbum(string Id, string Name, string[] MediaIds) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(PhotoAlbum a) => Guid.TryParseExact(a.Id, "N", out _) && !string.IsNullOrWhiteSpace(a.Name) && a.Name.Length <= 100 && a.MediaIds is { Length: <= 10000 } &&
        a.MediaIds.All(id => Guid.TryParseExact(id, "N", out _)) && a.MediaIds.Distinct(StringComparer.Ordinal).Count() == a.MediaIds.Length;
}
