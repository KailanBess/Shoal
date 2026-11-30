using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;
using System.Globalization;
using Shoal.Utilities.Core;

namespace FishNet.Linux.Core;

public sealed record LinkRecord(string Id, string Name, string Kind, string Target, string Collection, string? BrowserId) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(LinkRecord r)
    {
        if (!Guid.TryParseExact(r.Id, "N", out _) || string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100 || string.IsNullOrWhiteSpace(r.Collection) || r.Collection.Length > 100 || r.Target == null || r.Target.Length > 4096) return false;
        if (r.Kind is "App" or "Browser") return Path.IsPathFullyQualified(r.Target) && r.BrowserId == null;
        if (r.Kind != "Website" || !Guid.TryParseExact(r.BrowserId, "N", out _)) return false;
        try { _ = MediaFiles.Https(r.Target); return true; } catch (InvalidDataException) { return false; }
    }
}
public sealed record ConversionJob(string Id, string Source, string Destination, string Format, string State, DateTimeOffset RecordedAt, string? Sha256 = null) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(ConversionJob j) => Guid.TryParseExact(j.Id, "N", out _) && j.Source != null && j.Destination != null && Path.IsPathFullyQualified(j.Source) && Path.IsPathFullyQualified(j.Destination) &&
        j.Source.Length <= 4096 && j.Destination.Length <= 4096 && j.Format is "Wav" or "Mp3" or "Mp4" or "M4a" or "Flac" or "Wmv" && j.State is "Queued" or "Running" or "Completed" or "Failed" or "Canceled" && (j.Sha256 == null || System.Text.RegularExpressions.Regex.IsMatch(j.Sha256, "^[A-F0-9]{64}$"));
}
public sealed record PodcastFeed(string Id, string Name, string Url) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(PodcastFeed f)
    { try { _ = MediaFiles.Https(f.Url); return Guid.TryParseExact(f.Id, "N", out _) && !string.IsNullOrWhiteSpace(f.Name) && f.Name.Length <= 100; } catch (InvalidDataException) { return false; } }
}
public sealed record PodcastEpisode(string Id, string FeedId, string Title, string Url, DateTimeOffset? Published, string? LocalPath = null) : IIdentifiedRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(PodcastEpisode e)
    { try { _ = MediaFiles.Https(e.Url); return e.Id != null && System.Text.RegularExpressions.Regex.IsMatch(e.Id, "^[A-F0-9]{64}$") && Guid.TryParseExact(e.FeedId, "N", out _) && !string.IsNullOrWhiteSpace(e.Title) && e.Title.Length <= 512 && (e.LocalPath == null || Path.IsPathFullyQualified(e.LocalPath) && e.LocalPath.Length <= 4096); } catch (InvalidDataException) { return false; } }
}
public static class Podcasts
{
    private static HttpClient Client()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FishNet-Linux/0.1.0"); return client;
    }
    private static async Task<HttpResponseMessage> Open(HttpClient client, Uri uri, CancellationToken token)
    {
        for (int redirects = 0; redirects <= 5; redirects++)
        {
            var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                Uri? location = response.Headers.Location; response.Dispose(); if (location == null) throw new IOException("Feed redirect has no destination.");
                uri = MediaFiles.Https(new Uri(uri, location).AbsoluteUri); continue;
            }
            try { response.EnsureSuccessStatusCode(); return response; } catch { response.Dispose(); throw; }
        }
        throw new IOException("Too many HTTPS redirects.");
    }
    public static PodcastEpisode[] Parse(byte[] bytes, string feedId)
    {
        if (bytes.Length > 5 * 1024 * 1024 || !Guid.TryParseExact(feedId, "N", out _)) throw new InvalidDataException("Feed exceeds supported bounds.");
        using var input = new MemoryStream(bytes);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 5 * 1024 * 1024 });
        var xml = XDocument.Load(reader); var episodes = new List<PodcastEpisode>();
        foreach (var item in xml.Descendants("item").Take(201))
        {
            if (episodes.Count >= 200) break;
            string? url = item.Element("enclosure")?.Attribute("url")?.Value;
            string title = item.Element("title")?.Value.Trim() ?? "Untitled episode";
            if (url == null || title.Length is < 1 or > 512) continue;
            try
            {
                url = MediaFiles.Https(url).AbsoluteUri;
                DateTimeOffset? date = DateTimeOffset.TryParse(item.Element("pubDate")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed) ? parsed : null;
                string id = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(feedId + "\n" + url)));
                if (episodes.All(e => e.Id != id)) episodes.Add(new(id, feedId, title, url, date));
            }
            catch (InvalidDataException) { }
        }
        return episodes.ToArray();
    }
    public static async Task<PodcastEpisode[]> Refresh(PodcastFeed feed, CancellationToken token)
    {
        if (!PodcastFeed.Valid(feed)) throw new InvalidDataException("Invalid feed.");
        using var client = Client(); using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await Open(client, MediaFiles.Https(feed.Url), timeout.Token);
        if (response.Content.Headers.ContentLength > 5 * 1024 * 1024) throw new IOException("Feed exceeds 5 MiB.");
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token); using var output = new MemoryStream(); var buffer = new byte[81920]; int count;
        while ((count = await input.ReadAsync(buffer, timeout.Token)) != 0)
        { if (output.Length + count > 5 * 1024 * 1024) throw new IOException("Feed exceeded 5 MiB."); output.Write(buffer, 0, count); }
        return Parse(output.ToArray(), feed.Id);
    }
    public static async Task Download(PodcastEpisode episode, string destination, IEnumerable<string> protectedRoots, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(10)); token = timeout.Token;
        if (!PodcastEpisode.Valid(episode)) throw new InvalidDataException("Invalid episode.");
        destination = Path.GetFullPath(destination); Paths.RefuseLinks(destination);
        if (MediaFiles.Kind(destination) != "Music" || File.Exists(destination) || Directory.Exists(destination) || protectedRoots.Any(r => destination == Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)) || destination.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(r)) + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new IOException("Choose a new audio filename outside program/profile folders.");
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, ".fishnet-podcast-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var client = Client(); using var response = await Open(client, MediaFiles.Https(episode.Url), token);
            if (response.Content.Headers.ContentLength > 256L * 1024 * 1024) throw new IOException("Episode exceeds 256 MiB.");
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                var buffer = new byte[81920]; long total = 0; int count;
                while ((count = await input.ReadAsync(buffer, token)) != 0)
                { total += count; if (total > 256L * 1024 * 1024) throw new IOException("Episode exceeded 256 MiB."); await output.WriteAsync(buffer.AsMemory(0, count), token); }
                if (total == 0) throw new IOException("Episode response was empty."); await output.FlushAsync(token); output.Flush(true);
            }
            token.ThrowIfCancellationRequested(); Paths.RefuseLinks(destination); File.Move(temporary, destination);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
