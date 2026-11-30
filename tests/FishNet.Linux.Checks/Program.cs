using FishNet.Linux.Core;
using Shoal.Utilities.Core;
using System.Text;

string root = Path.Combine(Path.GetTempPath(), "fishnet-linux-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); int checks = 0;
void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); checks++; }
async Task Refuses(Func<Task> run, string name)
{ bool refused = false; try { await run(); } catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OperationCanceledException) { refused = true; } Check(refused, name); }
try
{
    string audio = Path.Combine(root, "generated.wav");
    using (var file = File.Create(audio)) using (var writer = new BinaryWriter(file))
    {
        writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(32036); writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(8000); writer.Write(16000); writer.Write((short)2); writer.Write((short)16); writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(32000); writer.Write(new byte[32000]);
    }
    Check(MediaFiles.Kind(audio) == "Music" && MediaFiles.Kind("clip.mkv") == "Videos" && MediaFiles.Kind("document.pdf") == "Documents", "platform-independent media kinds");
    var media = new MediaRecord(Guid.NewGuid().ToString("N"), audio, "Generated", "Music");
    using (var library = new RecordFile<MediaRecord>(Path.Combine(root, "library.json"), MediaRecord.Valid)) { library.Save([media]); Check(library.Records.Count == 1, "media profile persistence"); }
    var smart = new PlaylistRecord(Guid.NewGuid().ToString("N"), "Generated smart", [], "Generated", root, "Unplayed", true);
    Check(PlaylistRecord.Valid(smart) && smart.Resolve([media]).Single() == audio && smart.Resolve([media with { LastPlayed = DateTimeOffset.UtcNow }]).Length == 0, "smart list and history filters");
    var scan = MediaFiles.Scan(root); Check(scan.Complete && scan.Paths.SequenceEqual([audio]), "bounded local import");
    string m3u = Path.Combine(root, "list.m3u"); await File.WriteAllTextAsync(m3u, "#EXTM3U\ngenerated.wav\n"); Check(MediaFiles.ReadM3u(m3u).Single() == audio, "relative local M3U paths");
    await File.WriteAllTextAsync(m3u, "https://example.invalid/track.mp3\n"); await Refuses(() => Task.Run(() => MediaFiles.ReadM3u(m3u)), "M3U network entries refused");
    foreach (string invalid in new[] { "http://example.invalid", "https://user:secret@example.invalid", "https://example.invalid/#fragment", "file:///tmp/private" })
        await Refuses(() => Task.Run(() => MediaFiles.Https(invalid)), "radio address restrictions");
    var start = MpvSession.StartInfo(Path.Combine(root, "socket")); Check(!start.UseShellExecute && start.ArgumentList.Contains("--no-config") && start.ArgumentList.Contains("--load-scripts=no") && start.ArgumentList.Contains("--ytdl=no"), "isolated decoder configuration");
    string exported = Path.Combine(root, "export.json"); await MediaFiles.ExportNew(exported, Encoding.UTF8.GetBytes("generated"), [], default);
    await Refuses(() => MediaFiles.ExportNew(exported, [], [], default), "new-file export refuses overwrite");
    await Refuses(() => MediaFiles.ExportNew(Path.Combine(root, "protected.json"), [], [root], default), "export protects profiles");
    if (OperatingSystem.IsLinux())
    {
        await using (var player = new MpvSession(true))
        {
            await player.Start(); var idle = await player.Snapshot(); Check(idle.Idle == true && idle.Duration == null, "real backend distinguishes idle and unknown duration");
            await player.PlayLocal(audio, 0);
            PlaybackSnapshot snapshot = await player.Snapshot();
            for (int i = 0; i < 50 && snapshot.Duration == null; i++) { await Task.Delay(100); snapshot = await player.Snapshot(); }
            Check(snapshot.Duration is >= 1.9 and <= 2.1 && snapshot.Error == null, "actual generated WAV decode");
            await player.Pause(true); Check((await player.Snapshot()).Paused == true, "real pause roundtrip");
            await player.Seek(0.5); await Task.Delay(100); Check((await player.Snapshot()).Position is >= 0.4 and <= 0.7, "real seek roundtrip");
            await player.Volume(25); await player.Speed(1.25); Check(true, "actual volume/speed commands accepted");
            await Refuses(() => player.Volume(double.NaN), "invalid volume refused");
            await Refuses(() => player.PlayRadio("http://example.invalid"), "radio refuses insecure address without connection");
            await player.Stop();
            string damaged = Path.Combine(root, "damaged.wav"); File.WriteAllText(damaged, "not a wave"); await player.PlayLocal(damaged, 0);
            snapshot = await player.Snapshot(); for (int i = 0; i < 50 && snapshot.Error == null; i++) { await Task.Delay(100); snapshot = await player.Snapshot(); }
            Check(!string.IsNullOrEmpty(snapshot.Error), "decoder failure retained as actual error");
        }
        string converted = Path.Combine(root, "converted.mp3"); string originalHash = Paths.Hash(audio);
        var result = await MediaConversion.Convert(audio, converted, MediaFormat.Mp3, []);
        Check(result.Bytes > 0 && result.Duration is >= 1.9 and <= 2.5 && Paths.Hash(audio) == originalHash, "real FFmpeg conversion/ffprobe verification preserves source");
        await Refuses(() => MediaConversion.Convert(audio, converted, MediaFormat.Mp3, []), "conversion preserves prior destination");
        string canceled = Path.Combine(root, "cancel.wav"); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Refuses(() => MediaConversion.Convert(audio, canceled, MediaFormat.Wav, [], cancellation.Token), "conversion cancellation");
        Check(!File.Exists(canceled) && Paths.Hash(audio) == originalHash, "cancellation preserves source and publishes no output");
        string invalidSource = Path.Combine(root, "invalid.mp3"); File.WriteAllText(invalidSource, "not an mp3");
        await Refuses(() => MediaConversion.Convert(invalidSource, Path.Combine(root, "failed.wav"), MediaFormat.Wav, []), "actual decoder failure in conversion");
        Check(!File.Exists(Path.Combine(root, "failed.wav")) && !Directory.EnumerateFiles(root, ".fishnet-convert-*").Any(), "failed conversion cleans temporary output");
    }
    Console.WriteLine($"Passed {checks} FishNet Linux checks. Generated local media only; null audio/video output is not physical playback acceptance.");
}
finally { Directory.Delete(root, true); }
