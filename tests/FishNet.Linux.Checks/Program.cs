using FishNet.Linux.Core;
using Shoal.Utilities.Core;
using System.Text;

string root = Path.Combine(Path.GetTempPath(), "fishnet-linux-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); int checks = 0;
void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); checks++; }
async Task Refuses(Func<Task> run, string name)
{ bool refused = false; try { await run(); } catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OperationCanceledException or System.Xml.XmlException) { refused = true; } Check(refused, name); }
try
{
    using (var canceled = new CancellationTokenSource())
    {
        canceled.Cancel();
        var missingTool = new System.Diagnostics.ProcessStartInfo(Path.Combine(root, "must-never-start"))
        { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        bool stoppedBeforeStart = false;
        try { await ProtectedPdf.Decrypt(missingTool, [], TimeSpan.FromSeconds(1), canceled.Token); }
        catch (OperationCanceledException) { stoppedBeforeStart = true; }
        Check(stoppedBeforeStart, "canceled protected-PDF operation refuses before starting a backend");
    }
    foreach (string icon in new[] { "src/FishNet.Linux/Assets/FishNet.ico", "src/Aquarium.Linux/Assets/Aquarium.ico" })
    {
        using var sourceIcon = File.OpenRead(icon); using var png = IconArtwork.Png(sourceIcon);
        Check(png.Length > 24 && png.ToArray().AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}), "original icon PNG frame extracted without transforming artwork");
    }
    await Refuses(() => Task.Run(() => { using var bad = new MemoryStream(new byte[] {0,0,1,0,255,255}); using var png = IconArtwork.Png(bad); }), "invalid icon frame table refused");
    string audio = Path.Combine(root, "generated.wav");
    using (var file = File.Create(audio)) using (var writer = new BinaryWriter(file))
    {
        writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(128036); writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(8000); writer.Write(16000); writer.Write((short)2); writer.Write((short)16); writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(128000); writer.Write(new byte[128000]);
    }
    Check(MediaFiles.Kind(audio) == "Music" && MediaFiles.Kind("clip.mkv") == "Videos" && MediaFiles.Kind("document.pdf") == "Documents", "platform-independent media kinds");
    var media = new MediaRecord(Guid.NewGuid().ToString("N"), audio, "Generated", "Music");
    using (var library = new RecordFile<MediaRecord>(Path.Combine(root, "library.json"), MediaRecord.Valid)) { library.Save([media]); Check(library.Records.Count == 1, "media profile persistence"); }
    var smart = new PlaylistRecord(Guid.NewGuid().ToString("N"), "Generated smart", [], "Generated", root, "Unplayed", true);
    Check(PlaylistRecord.Valid(smart) && smart.Resolve([media]).Single() == audio && smart.Resolve([media with { LastPlayed = DateTimeOffset.UtcNow }]).Length == 0, "smart list and history filters");
    var albumRecord = new PhotoAlbum(Guid.NewGuid().ToString("N"), "Generated album", [media.Id]);
    Check(PhotoAlbum.Valid(albumRecord) && !PhotoAlbum.Valid(albumRecord with { MediaIds = [media.Id, media.Id] }), "stable album membership identities and duplicate refusal");
    var scan = MediaFiles.Scan(root); Check(scan.Complete && scan.Paths.SequenceEqual([audio]), "bounded local import");
    string m3u = Path.Combine(root, "list.m3u"); await File.WriteAllTextAsync(m3u, "#EXTM3U\ngenerated.wav\n"); Check(MediaFiles.ReadM3u(m3u).Single() == audio, "relative local M3U paths");
    await File.WriteAllTextAsync(m3u, "https://example.invalid/track.mp3\n"); await Refuses(() => Task.Run(() => MediaFiles.ReadM3u(m3u)), "M3U network entries refused");
    foreach (string invalid in new[] { "http://example.invalid", "https://user:secret@example.invalid", "https://example.invalid/#fragment", "file:///tmp/private" })
        await Refuses(() => Task.Run(() => MediaFiles.Https(invalid)), "radio address restrictions");
    var start = MpvSession.StartInfo(Path.Combine(root, "socket")); Check(!start.UseShellExecute && start.ArgumentList.Contains("--no-config") && start.ArgumentList.Contains("--load-scripts=no") && start.ArgumentList.Contains("--ytdl=no"), "isolated decoder configuration");
    string exported = Path.Combine(root, "export.json"); await MediaFiles.ExportNew(exported, Encoding.UTF8.GetBytes("generated"), [], default);
    await Refuses(() => MediaFiles.ExportNew(exported, [], [], default), "new-file export refuses overwrite");
    await Refuses(() => MediaFiles.ExportNew(Path.Combine(root, "protected.json"), [], [root], default), "export protects profiles");
    string feedId = Guid.NewGuid().ToString("N");
    var feedBytes = Encoding.UTF8.GetBytes("<rss><channel><item><title>Generated episode</title><enclosure url=\"https://example.invalid/generated.mp3\"/><pubDate>Sun, 29 Nov 2026 10:00:00 GMT</pubDate></item></channel></rss>");
    var parsedFeed = Podcasts.Parse(feedBytes, feedId); Check(parsedFeed.Length == 1 && PodcastEpisode.Valid(parsedFeed[0]) && parsedFeed[0].LocalPath == null, "offline RSS parsing with explicit enclosure records");
    Check(Podcasts.Parse(Encoding.UTF8.GetBytes("<rss><channel><item><title>Bad URL</title><enclosure url=\"file:///etc/passwd\"/></item></channel></rss>"), feedId).Length == 0, "RSS rejects non-HTTPS enclosure");
    await Refuses(() => Task.Run(() => Podcasts.Parse(Encoding.UTF8.GetBytes("<!DOCTYPE rss [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><rss>&x;</rss>"), feedId)), "RSS DTD/external entities refused");
    string repairRoot = Path.Combine(root, "repair-profile"), oldRoot = Path.Combine(root, "old-media"), newRoot = Path.Combine(root, "new-media");
    Directory.CreateDirectory(repairRoot); Directory.CreateDirectory(newRoot); string oldTrack = Path.Combine(oldRoot, "clip.wav"), newTrack = Path.Combine(newRoot, "clip.wav"); File.Copy(audio, newTrack);
    var repairedMedia = media with { Path = oldTrack, Extra = new() { ["FuturePath"] = System.Text.Json.JsonSerializer.SerializeToElement(oldTrack) } };
    void Seed<T>(string name, params T[] items) => File.WriteAllBytes(Path.Combine(repairRoot, name), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new RecordDocument<T> { Records = items.ToList(), Extra = new() { ["UnrelatedPath"] = System.Text.Json.JsonSerializer.SerializeToElement(oldTrack) } }));
    void SeedRepair()
    {
        Seed("media-v1.json", repairedMedia); Seed("playlists-v1.json", new PlaylistRecord(Guid.NewGuid().ToString("N"), "Generated", [oldTrack], Folder: oldRoot));
        Seed("settings-v1.json", new PlayerSettings(Queue: [oldTrack], QueueIndex: 0)); Seed("watches-v1.json", new WatchRecord(oldRoot));
        Seed("episodes-v1.json", new PodcastEpisode(new string('A', 64), feedId, "Generated", "https://example.invalid/fixture.mp3", null, oldTrack));
    }
    SeedRepair(); var repair = ProfileRepair.Prepare(repairRoot, oldRoot, newRoot);
    Check(repair.After.Count == 5 && repair.Changes.Any(c => c.Previous == oldTrack && c.Replacement == newTrack), "reviewed folder repair covers known record families");
    await Refuses(() => Task.Run(() => ProfileRepair.Apply(repairRoot, repair, n => { if (n == 1) throw new IOException("Generated publication failure"); })), "interrupted multi-record publication");
    Check(!ProfileRepair.Pending(repairRoot) && repair.Before.All(p => File.ReadAllBytes(Path.Combine(repairRoot, p.Key)).SequenceEqual(p.Value)), "failed publication restores exact original record bytes");
    string backups = ProfileRepair.Apply(repairRoot, repair);
    using (var repaired = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(repairRoot, "media-v1.json"))))
    {
        Check(repaired.RootElement.GetProperty("Records")[0].GetProperty("Path").GetString() == newTrack, "known media reference repaired");
        Check(repaired.RootElement.GetProperty("Records")[0].GetProperty("FuturePath").GetString() == oldTrack && repaired.RootElement.GetProperty("UnrelatedPath").GetString() == oldTrack, "unknown record/envelope fields remain untouched by path repair");
    }
    Check(File.ReadAllBytes(Path.Combine(backups, "media-v1.json")).SequenceEqual(repair.Before["media-v1.json"]) && File.ReadAllBytes(newTrack).SequenceEqual(File.ReadAllBytes(audio)), "repair retains original record backup and changes no media bytes");
    SeedRepair(); repair = ProfileRepair.Prepare(repairRoot, oldRoot, newRoot); File.AppendAllText(Path.Combine(repairRoot, "media-v1.json"), "\n"); string intervening = File.ReadAllText(Path.Combine(repairRoot, "media-v1.json"));
    await Refuses(() => Task.Run(() => ProfileRepair.Apply(repairRoot, repair)), "record changes after repair preview refused");
    Check(File.ReadAllText(Path.Combine(repairRoot, "media-v1.json")) == intervening && !ProfileRepair.Pending(repairRoot), "intervening records preserved before publication");
    SeedRepair(); repair = ProfileRepair.Prepare(repairRoot, oldRoot, newRoot);
    await Refuses(() => Task.Run(() => ProfileRepair.Apply(repairRoot, repair, n => { if (n == 1) { File.WriteAllText(Path.Combine(repairRoot, "media-v1.json"), "Generated intervening edit"); throw new IOException("Generated interruption"); } })), "rollback refuses unrecognized intervening edit");
    Check(ProfileRepair.Pending(repairRoot) && File.ReadAllText(Path.Combine(repairRoot, "media-v1.json")) == "Generated intervening edit", "unfinished marker retained and external edit not overwritten");
    File.WriteAllBytes(Path.Combine(repairRoot, "media-v1.json"), repair.After["media-v1.json"]); ProfileRepair.Recover(repairRoot);
    Check(!ProfileRepair.Pending(repairRoot) && repair.Before.All(p => File.ReadAllBytes(Path.Combine(repairRoot, p.Key)).SequenceEqual(p.Value)), "explicit recognized-state recovery restores exact originals");
    if (OperatingSystem.IsLinux())
    {
        async Task PdfPipeFixture(bool parentExits)
        {
            string identity = "fishnet-generated-pdf-" + Guid.NewGuid().ToString("N");
            string pidFile = Path.Combine(root, identity + ".pid");
            var command = new System.Diagnostics.ProcessStartInfo("/usr/bin/python3")
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { "-c", "import subprocess,sys,time,pathlib; child=subprocess.Popen([sys.executable,'-c','import time; time.sleep(20)',sys.argv[2]],stdout=subprocess.DEVNULL); pathlib.Path(sys.argv[1]).write_text(str(child.pid)); sys.stdout.buffer.write(b'generated fixture bytes'); sys.stdout.flush(); " + (parentExits ? "sys.exit(0)" : "time.sleep(20)"), pidFile, identity }) command.ArgumentList.Add(arg);
            bool Running(int pid)
            {
                string proc = "/proc/" + pid;
                try
                {
                    string state = File.ReadAllText(proc + "/stat");
                    return state[(state.LastIndexOf(')') + 2)..][0] is not ('Z' or 'X') && File.ReadAllText(proc + "/cmdline").Split('\0').Contains(identity);
                }
                catch (IOException) { return false; }
            }
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await Refuses(() => ProtectedPdf.Decrypt(command, [], TimeSpan.FromSeconds(1), default), "protected-PDF deadline cancels inherited stderr with parent " + (parentExits ? "exited" : "running"));
                Check(elapsed.Elapsed < TimeSpan.FromSeconds(5), "protected-PDF cleanup returns before an inherited stderr holder exits");
                Check(File.Exists(pidFile), "generated inherited-stderr child actually started");
                int pid = int.Parse(File.ReadAllText(pidFile));
                if (!parentExits) Check(!Running(pid), "timeout stops the live backend's generated descendant");
            }
            finally
            {
                // An already exited parent cannot be traversed by Kill(tree).
                // Remove only our identified generated fixture; product code
                // does not search for or terminate unrelated/orphan processes.
                if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile), out int pid) && Running(pid))
                    try { System.Diagnostics.Process.GetProcessById(pid).Kill(); } catch (ArgumentException) { }
            }
        }
        await PdfPipeFixture(false);
        await PdfPipeFixture(true);
        var timeoutWatch = System.Diagnostics.Stopwatch.StartNew();
        await Refuses(() => NativeProcess.Run("/usr/bin/python3", ["-c", "import subprocess,sys,time; subprocess.Popen([sys.executable,'-c','import time; time.sleep(20)']); time.sleep(20)"], TimeSpan.FromMilliseconds(500), default), "native tool timeout cancels a child holding inherited output pipes");
        Check(timeoutWatch.Elapsed < TimeSpan.FromSeconds(5), "decoder timeout returns promptly instead of waiting for inherited pipe handles");
        await using (var player = new MpvSession(true))
        {
            await player.Start(); var idle = await player.Snapshot(); Check(idle.Idle == true && idle.Duration == null, "real backend distinguishes idle and unknown duration");
            await player.PlayLocal(audio, 0);
            PlaybackSnapshot snapshot = await player.Snapshot();
            for (int i = 0; i < 50 && snapshot.Duration == null; i++) { await Task.Delay(100); snapshot = await player.Snapshot(); }
            Check(snapshot.Duration is >= 7.9 and <= 8.1 && snapshot.Error == null, "actual generated WAV decode");
            await player.Pause(true); Check((await player.Snapshot()).Paused == true, "real pause roundtrip");
            Console.WriteLine("Paused before seek: " + System.Text.Json.JsonSerializer.Serialize(await player.Snapshot()));
            // The real null-audio backend reports a buffered playback clock (~145 ms
            // behind its seek target in this fixture). Qualify a four-second seek
            // with a 250 ms observation tolerance, without claiming sample accuracy.
            await player.Seek(4); snapshot = await player.Snapshot();
            for (int i = 0; i < 50 && snapshot.Position is not (>= 3.75 and <= 4.25); i++) { await Task.Delay(100); snapshot = await player.Snapshot(); }
            Console.WriteLine("Observed after seek: " + System.Text.Json.JsonSerializer.Serialize(snapshot));
            Check(snapshot.Position is >= 3.75 and <= 4.25 && snapshot.Paused == true, "real seek roundtrip");
            await player.Volume(25); await player.Speed(1.25); Check(true, "actual volume/speed commands accepted");
            await Refuses(() => player.Volume(double.NaN), "invalid volume refused");
            await Refuses(() => player.PlayRadio("http://example.invalid"), "radio refuses insecure address without connection");
            await player.Stop();
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
                string disguised = Path.Combine(root, "hidden-playlist.mp3");
                await File.WriteAllTextAsync(disguised, $"#EXTM3U\nhttp://127.0.0.1:{port}/must-not-be-requested.wav\n");
                await player.PlayLocal(disguised, 0);
                snapshot = await player.Snapshot();
                for (int i = 0; i < 50 && snapshot.Error == null; i++) { await Task.Delay(100); snapshot = await player.Snapshot(); }
                Check(snapshot.Error != null && !listener.Pending(), "a disguised local playlist is refused without connecting to its hidden network target");
                await player.Stop();
            }
            finally { listener.Stop(); }
            string damaged = Path.Combine(root, "damaged.wav"); File.WriteAllText(damaged, "not a wave"); await player.PlayLocal(damaged, 0);
            snapshot = await player.Snapshot(); for (int i = 0; i < 50 && snapshot.Error == null; i++) { await Task.Delay(100); snapshot = await player.Snapshot(); }
            Check(!string.IsNullOrEmpty(snapshot.Error), "decoder failure retained as actual error");
        }
        string converted = Path.Combine(root, "converted.mp3"); string originalHash = Paths.Hash(audio);
        var result = await MediaConversion.Convert(audio, converted, MediaFormat.Mp3, []);
        Check(result.Bytes > 0 && result.Duration is >= 7.9 and <= 8.5 && Paths.Hash(audio) == originalHash, "real FFmpeg conversion/ffprobe verification preserves source");
        foreach (var format in new[] { MediaFormat.Wav, MediaFormat.M4a, MediaFormat.Flac })
        { var output = await MediaConversion.Convert(audio, Path.Combine(root, "format-" + format + MediaConversion.Extension(format)), format, []); Check(output.Bytes > 0 && output.Duration > 0 && Paths.Hash(audio) == originalHash, "actual " + format + " audio output and source preservation"); }
        string video = Path.Combine(root, "video.mp4");
        var generatedVideo = await NativeProcess.Run("/usr/bin/ffmpeg", ["-nostdin", "-v", "error", "-f", "lavfi", "-i", "color=c=blue:s=80x64:r=10", "-t", "0.5", "-c:v", "libx264", "-threads", "1", "-pix_fmt", "yuv420p", video], TimeSpan.FromSeconds(10), default);
        Check(generatedVideo.ExitCode == 0, "generated lawful video fixture");
        foreach (var format in new[] { MediaFormat.Mp4, MediaFormat.Wmv })
        { var output = await MediaConversion.Convert(video, Path.Combine(root, "format-" + format + MediaConversion.Extension(format)), format, []); var codec = await NativeProcess.Run("/usr/bin/ffprobe", ["-v", "error", "-show_entries", "stream=codec_type,codec_name", "-of", "json", output.Path], TimeSpan.FromSeconds(10), default); Check(output.Bytes > 0 && codec.Output.Contains(format == MediaFormat.Mp4 ? "h264" : "wmv2", StringComparison.Ordinal), "actual " + format + " video encoding"); }
        await Refuses(() => MediaConversion.Convert(audio, converted, MediaFormat.Mp3, []), "conversion preserves prior destination");
        string canceled = Path.Combine(root, "cancel.wav"); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Refuses(() => MediaConversion.Convert(audio, canceled, MediaFormat.Wav, [], cancellation.Token), "conversion cancellation");
        Check(!File.Exists(canceled) && Paths.Hash(audio) == originalHash, "cancellation preserves source and publishes no output");
        string invalidSource = Path.Combine(root, "invalid.mp3"); File.WriteAllText(invalidSource, "not an mp3");
        await Refuses(() => MediaConversion.Convert(invalidSource, Path.Combine(root, "failed.wav"), MediaFormat.Wav, []), "actual decoder failure in conversion");
        Check(!File.Exists(Path.Combine(root, "failed.wav")) && !Directory.EnumerateFiles(root, ".fishnet-convert-*").Any(), "failed conversion cleans temporary output");
        string photo = Path.Combine(root, "generated.png");
        var makePhoto = await NativeProcess.Run("/usr/bin/convert", ["-size", "3x2", "xc:red", "-set", "comment", "Generated metadata fixture", photo], TimeSpan.FromSeconds(10), default);
        Check(makePhoto.ExitCode == 0, "generated raster fixture"); string photoHash = Paths.Hash(photo);
        var info = await VisualMedia.Information(photo); Check(info.Width == 3 && info.Height == 2 && info.Frames == 1, "actual raster metadata");
        string literalName = Path.Combine(root, "literal[3].png"); File.Copy(photo, literalName); Check((await VisualMedia.Information(literalName)).Width == 3, "photo filename is not interpreted as native frame syntax");
        var preview = await VisualMedia.PreviewPhoto(photo); Check(preview.Length > 0, "bounded auto-oriented photo preview");
        string edited = Path.Combine(root, "edited.png"); await VisualMedia.ExportPhoto(photo, edited, new(1, 0, 0, 2, 2, 10), []);
        info = await VisualMedia.Information(edited); Check(info.Width == 2 && info.Height == 2 && Paths.Hash(photo) == photoHash, "actual crop/rotate/brightness export preserves source");
        var metadata = await NativeProcess.Run("/usr/bin/identify", ["-verbose", edited], TimeSpan.FromSeconds(10), default);
        Check(!metadata.Output.Contains("Generated metadata fixture", StringComparison.Ordinal), "photo copy strips source metadata");
        using (var tags = TagLib.File.Create(converted)) { tags.Tag.Comment = "Generated comment retained"; tags.Save(); }
        string originalMp3 = Paths.Hash(converted); var tagReview = AudioMetadata.Review(converted);
        string backup = await AudioMetadata.Save(converted, new("Generated title", "Fixture artist", "Fixture album", 2026, 1), photo, reviewedHash: tagReview.Sha256);
        var updatedTags = AudioMetadata.Read(converted);
        Check(updatedTags.Title == "Generated title" && updatedTags.Year == 2026 && Paths.Hash(backup) == originalMp3, "MP3 tag edit retains exact original backup");
        using (var tags = TagLib.File.Create(converted)) Check(tags.Tag.Comment == "Generated comment retained" && tags.Tag.Pictures.Length == 1, "other MP3 tags retained and explicit cover replacement applied");
        Check((await AudioMetadata.CoverPreview(converted, default)) is { Length: > 0 }, "recorded MP3 artwork decoded through bounded raster adapter");
        tagReview = AudioMetadata.Review(converted); await File.AppendAllTextAsync(converted, "generated external edit"); string externallyChanged = Paths.Hash(converted);
        await Refuses(() => AudioMetadata.Save(converted, tagReview.Tags, null, reviewedHash: tagReview.Sha256), "tag edits refuse stale reviewed source");
        Check(Paths.Hash(converted) == externallyChanged && !Directory.EnumerateFiles(root, ".fishnet-tags-*").Any(), "stale tag conflict preserves source and cleans temporary copy");
        await Refuses(() => VisualMedia.ExportPhoto(photo, photo, new(), []), "photo source overwrite refused");
        await Refuses(() => VisualMedia.ExportPhoto(photo, Path.Combine(root, "outside.png"), new(0, 10), []), "out-of-bounds crop refused");
        string pdf = Path.Combine(root, "generated.pdf");
        var objects = new[] { "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R 5 0 R] /Count 2 >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R >>", "<< /Length 24 >>\nstream\n1 0 0 rg 0 0 100 100 re f\nendstream", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 6 0 R >>", "<< /Length 24 >>\nstream\n0 0 1 rg 0 0 100 100 re f\nendstream" };
        string red = "1 0 0 rg 0 0 100 100 re f\n", blue = "0 0 1 rg 0 0 100 100 re f\n";
        objects[3] = $"<< /Length {red.Length} >>\nstream\n{red}endstream"; objects[5] = $"<< /Length {blue.Length} >>\nstream\n{blue}endstream";
        var document = new StringBuilder("%PDF-1.4\n"); var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++) { offsets.Add(document.Length); document.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
        int xref = document.Length; document.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n"); foreach (int offset in offsets) document.Append(offset.ToString("D10") + " 00000 n \n");
        document.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"); File.WriteAllText(pdf, document.ToString(), Encoding.ASCII);
        Check(await VisualMedia.PdfPages(pdf) == 2, "actual two-page PDF metadata");
        byte[] first = await VisualMedia.PreviewPdf(pdf, 1), second = await VisualMedia.PreviewPdf(pdf, 2);
        Check(first.Length > 0 && second.Length > 0 && !first.SequenceEqual(second), "actual PDF page navigation renders distinct pages");
        await Refuses(() => VisualMedia.PreviewPdf(pdf, 3), "invalid PDF page refused");
        string encrypted = Path.Combine(root, "protected.pdf");
        var encrypt = await NativeProcess.Run("/usr/bin/qpdf", ["--encrypt", "GeneratedFixtureOnly", "GeneratedOwnerOnly", "256", "--", pdf, encrypted], TimeSpan.FromSeconds(10), default);
        Check(encrypt.ExitCode == 0, "generated encrypted PDF fixture"); string encryptedHash = Paths.Hash(encrypted);
        await Refuses(() => VisualMedia.PdfPages(encrypted), "protected PDF requires explicit opening credential");
        await Refuses(() => ProtectedPdf.Open(encrypted, "WrongGeneratedFixture"), "incorrect PDF password refused without source mutation");
        var pdfStart = ProtectedPdf.StartInfo(encrypted);
        Check(pdfStart.RedirectStandardInput && pdfStart.ArgumentList.Contains("--password-file=-") && !pdfStart.ArgumentList.Any(a => a.Contains("GeneratedFixtureOnly", StringComparison.Ordinal)), "PDF password absent from process arguments");
        using (var opened = await ProtectedPdf.Open(encrypted, "GeneratedFixtureOnly"))
        { Check(opened.Pages == 2 && (await opened.Preview(2)).Length > 0, "actual password-protected page rendering through private pipes"); }
        Check(Paths.Hash(encrypted) == encryptedHash, "encrypted PDF original preserved");
    }
    Console.WriteLine($"Passed {checks} FishNet Linux checks. Generated local media only; null audio/video output is not physical playback acceptance.");
}
finally { Directory.Delete(root, true); }

