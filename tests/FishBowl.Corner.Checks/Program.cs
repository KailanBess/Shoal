using FishBowl.Corner.Core;
using Shoal.Utilities.Core;
using SkiaSharp;
using System.Security.Cryptography;
using System.Text.Json;

int checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS " + name); checks++; }
void Refuses(Action action, string name) { bool refused = false; try { action(); } catch (Exception error) when (error is IOException or InvalidDataException or JsonException) { refused = true; } Check(refused, name); }
byte[] Png(int width, int height)
{ using var image = new SKBitmap(width, height); image.Erase(SKColors.Transparent); image.SetPixel(width - 1, height - 1, SKColors.Red); using var png = image.Encode(SKEncodedImageFormat.Png, 100); return png.ToArray(); }
byte[] gif = Convert.FromBase64String("R0lGODlhAgACAIEAAAAAAP8AAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQJCAAAACwAAAAAAgACAAAIBgABCAwQEAAh+QQJDAAAACwAAAAAAgACAIEAAAAAAP8AAAAAAAAIBgABCAwQEAA7");
if (args.Length == 2 && args[0] == "--ui-fixture")
{
    string directory = Path.GetFullPath(args[1]);
    if (!Path.GetFileName(directory).StartsWith("fishbowl-corner-", StringComparison.Ordinal) || Directory.EnumerateFileSystemEntries(directory).Any()) throw new IOException("Requires a new generated-fixture directory.");
    Directory.CreateDirectory(Path.Combine(directory, "FishBowl", "Launcher", "Characters"));
    string name = Characters.Import(Path.Combine(directory, "FishBowl", "Launcher", "Characters"), gif);
    using (var preference = new RecordFile<CharacterPreference>(Path.Combine(directory, "FishBowl", "Launcher", "character-v1.json"), CharacterPreference.Valid, 1)) preference.Save([new(name, true)]);
    Console.WriteLine("Generated two-frame transparent character fixture only."); return;
}
if (args.Length == 1 && args[0] == "--download-slime")
{
    byte[] slime = await Characters.DownloadSlime(); var decoded = Characters.Decode(slime);
    Console.WriteLine(JsonSerializer.Serialize(new { Bytes = slime.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(slime)), Frames = decoded.Count, Source = Characters.SlimeSource })); return;
}
if (args.Length != 0) throw new ArgumentException("Unexpected test arguments");
var pngFrames = Characters.Decode(Png(2, 2));
using (var original = new MemoryStream(Png(1254, 1254)))
using (var artwork = Characters.OriginalIcon(original))
using (var frame = SKBitmap.Decode(artwork)) Check(frame.Width == 48 && frame.Height == 48, "large original bundled artwork is resized independently of import limits");
Check(pngFrames.Count == 1, "static PNG decoded");
using (var frame = SKBitmap.Decode(pngFrames[0].Png)) { Check(frame.Width == 48 && frame.Height == 48, "bounded 48-pixel frame"); Check(frame.GetPixel(0, 0).Alpha == 0, "PNG alpha preserved"); }
var animation = Characters.Decode(gif);
Check(animation.Count == 2, "all GIF frames decoded");
Check(animation[0].Milliseconds == 80 && animation[1].Milliseconds == 120, "GIF frame durations respected");
Check(!animation[0].Png.AsSpan().SequenceEqual(animation[1].Png), "actual distinct animated frames");
using (var frame = SKBitmap.Decode(animation[1].Png)) { Check(frame.GetPixel(0, 0).Alpha == 0, "GIF transparency preserved after composition"); Check(frame.GetPixel(47, 47).Blue == 255, "later GIF frame contains its actual blue pixel"); }
Refuses(() => Characters.Decode(new byte[Characters.MaximumBytes + 1]), "encoded size limit");
Refuses(() => Characters.Decode(Png(1025, 1)), "dimension limit before frame expansion");
Refuses(() => Characters.Decode("not an image"u8.ToArray()), "invalid image refused");
using (var image = new SKBitmap(1, 1)) { using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 80); Refuses(() => Characters.Decode(jpeg.ToArray()), "non-PNG/GIF refused"); }
Check(!CharacterPreference.Valid(new("../external.image", true)), "preference path traversal refused");
Check(!CharacterPreference.Valid(new(new string('G', 64) + ".image", true)), "non-hash image name refused");
string temporary = Path.Combine(Path.GetTempPath(), "fishbowl-corner-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temporary);
try
{
    string name = Characters.Import(temporary, gif), again = Characters.Import(temporary, gif);
    Check(name == again && Directory.GetFiles(temporary).Length == 1, "content addressed import is stable");
    Check(File.ReadAllBytes(Path.Combine(temporary, name)).AsSpan().SequenceEqual(gif), "original encoded image retained");
    string preferencePath = Path.Combine(temporary, "character.json");
    File.WriteAllText(preferencePath, "{\"Version\":1,\"future\":7,\"Records\":[{\"Image\":\"\",\"Animate\":true,\"futureRecord\":8}]}");
    using (var preferences = new RecordFile<CharacterPreference>(preferencePath, CharacterPreference.Valid, 1)) preferences.Save([preferences.Records[0] with { Animate = false }]);
    string saved = File.ReadAllText(preferencePath);
    Check(saved.Contains("futureRecord") && saved.Contains("future") && saved.Contains("false"), "unknown preference fields survive saves");
    File.WriteAllText(preferencePath, "{\"Version\":1,\"Records\":[{\"Image\":\"\",\"Animate\":\"true\"}]}");
    string invalid = File.ReadAllText(preferencePath);
    Refuses(() => { using var ignored = new RecordFile<CharacterPreference>(preferencePath, CharacterPreference.Valid, 1); }, "strict boolean preference type");
    Check(File.ReadAllText(preferencePath) == invalid, "invalid preference bytes preserved");
    if (!OperatingSystem.IsWindows())
    {
        Check(File.GetUnixFileMode(Path.Combine(temporary, name)) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "private imported image permissions");
        string link = Path.Combine(temporary, "linked.gif"); File.CreateSymbolicLink(link, Path.Combine(temporary, name));
        Refuses(() => Characters.Read(link), "linked character input refused");
    }
}
finally
{
    // Only this newly generated test directory is eligible for cleanup.
    if (Path.GetDirectoryName(temporary) != Path.TrimEndingDirectorySeparator(Path.GetTempPath()) || !Path.GetFileName(temporary).StartsWith("fishbowl-corner-", StringComparison.Ordinal) || new DirectoryInfo(temporary).LinkTarget != null) throw new IOException("Unexpected fixture cleanup target");
    Directory.Delete(temporary, true);
}
Console.WriteLine($"{checks} native character checks passed.");
