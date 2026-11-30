using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FishTank.Linux.Core;
using Shoal.Utilities.Core;
using SkiaSharp;

namespace FishBowl.Corner.Core;

public sealed record CharacterPreference([property: JsonRequired] string Image, [property: JsonRequired] bool Animate)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(CharacterPreference value) => value.Image != null && (value.Image.Length == 0 ||
        value.Image.Length == 70 && value.Image.EndsWith(".image", StringComparison.Ordinal) && value.Image[..64].All(char.IsAsciiHexDigitLower));
}
public sealed record CharacterFrame(byte[] Png, int Milliseconds);
public static class Characters
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    public const string SlimeSource = "https://dragonquest.fandom.com/wiki/File:DQERDTRI_HD2D_-_Slime_idle.gif";
    private static readonly Uri SlimeGif = new("https://static.wikia.nocookie.net/dragonquest/images/1/1b/DQERDTRI_HD2D_-_Slime_idle.gif/revision/latest?cb=20251114002556&format=original");
    public static MemoryStream OriginalIcon(Stream original)
    {
        // The pinned FishBowl artwork is 1254x1254, and its ICO has DIB frames.
        // Produce a small faithful raster from that bundled PNG without widening
        // the separate, user-imported character limits or teaching every app ICO.
        using var input = new MemoryStream(); byte[] buffer = new byte[8192]; int count;
        while ((count = original.Read(buffer)) != 0)
        { if (input.Length + count > 2 * 1024 * 1024) throw new InvalidDataException("Bundled icon exceeds 2 MiB."); input.Write(buffer, 0, count); }
        using var data = SKData.CreateCopy(input.ToArray());
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Bundled icon is unreadable.");
        if (codec.EncodedFormat != SKEncodedImageFormat.Png || codec.Info.Width is < 1 or > 2048 || codec.Info.Height is < 1 or > 2048 || codec.FrameCount > 1)
            throw new InvalidDataException("Unexpected bundled FishBowl artwork.");
        using var decoded = SKBitmap.Decode(data) ?? throw new InvalidDataException("Bundled icon is incomplete.");
        using var resized = decoded.Resize(new SKImageInfo(48, 48, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.High) ?? throw new InvalidDataException("Bundled icon could not be scaled.");
        using var png = resized.Encode(SKEncodedImageFormat.Png, 100);
        return new MemoryStream(png.ToArray(), writable: false);
    }
    public static IReadOnlyList<CharacterFrame> Decode(byte[] bytes)
    {
        if (bytes.Length is < 8 or > MaximumBytes) throw new InvalidDataException("Choose a PNG or GIF up to 4 MiB.");
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Character image could not be decoded.");
        if (codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Gif)) throw new InvalidDataException("Choose a PNG or GIF.");
        var info = codec.Info;
        int count = Math.Max(1, codec.FrameCount);
        if (info.Width is < 1 or > 1024 || info.Height is < 1 or > 1024 || count > 300 || (long)info.Width * info.Height * count > 32_000_000)
            throw new InvalidDataException("Image exceeds 1024 pixels, 300 frames or the decoded animation limit.");
        var frames = new List<CharacterFrame>();
        var metadata = codec.FrameInfo;
        for (int index = 0; index < count; index++)
        {
            using var decoded = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            decoded.Erase(SKColors.Transparent);
            // PriorFrame=-1 asks Skia to compose all required frames, including
            // disposal/blending, instead of treating delta GIF frames as images.
            var result = codec.GetPixels(decoded.Info, decoded.GetPixels(), new SKCodecOptions(index, -1));
            if (result != SKCodecResult.Success) throw new InvalidDataException("Character image contains an incomplete or unsupported frame.");
            using var thumbnail = new SKBitmap(48, 48, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(thumbnail))
            using (var paint = new SKPaint { FilterQuality = SKFilterQuality.None })
            {
                canvas.Clear(SKColors.Transparent);
                float scale = Math.Min(48f / info.Width, 48f / info.Height);
                float width = info.Width * scale, height = info.Height * scale;
                canvas.DrawBitmap(decoded, new SKRect((48 - width) / 2, (48 - height) / 2, (48 + width) / 2, (48 + height) / 2), paint);
            }
            using var encoded = thumbnail.Encode(SKEncodedImageFormat.Png, 100);
            frames.Add(new(encoded.ToArray(), metadata.Length > index ? Math.Clamp(metadata[index].Duration, 40, 10000) : 100));
        }
        return frames;
    }
    public static byte[] Read(string path) => LocalFiles.Read(path, MaximumBytes).Bytes;
    public static string Import(string directory, byte[] bytes)
    {
        _ = Decode(bytes);
        Paths.RefuseLinks(directory); Directory.CreateDirectory(directory); Paths.RefuseLinks(directory);
        string name = Convert.ToHexStringLower(SHA256.HashData(bytes)) + ".image";
        string destination = Path.Combine(directory, name);
        if (File.Exists(destination))
        {
            if (!SHA256.HashData(Read(destination)).AsSpan().SequenceEqual(SHA256.HashData(bytes))) throw new IOException("Existing character content differs.");
            return name;
        }
        LocalFiles.PublishNew(destination, bytes);
        return name;
    }
    public static async Task<byte[]> DownloadSlime(CancellationToken cancellation = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None };
        using var client = new HttpClient(handler); client.DefaultRequestHeaders.UserAgent.ParseAdd("FishBowl-Shoal/1.34");
        using var response = await client.GetAsync(SlimeGif, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType != "image/gif" || response.Content.Headers.ContentLength > MaximumBytes)
            throw new IOException("The character source did not return a bounded GIF.");
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var output = new MemoryStream(); byte[] buffer = new byte[8192]; int count;
        while ((count = await input.ReadAsync(buffer, timeout.Token)) != 0)
        { if (output.Length + count > MaximumBytes) throw new IOException("Character download exceeds 4 MiB."); await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token); }
        timeout.Token.ThrowIfCancellationRequested();
        byte[] bytes = output.ToArray(); _ = await Task.Run(() => Decode(bytes), timeout.Token); timeout.Token.ThrowIfCancellationRequested(); return bytes;
    }
}
