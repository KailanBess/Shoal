using Avalonia.Controls;
using FishNet.Linux.Core;
using Shoal.Utilities.Core;
using System.Globalization;

namespace FishNet.Linux;

public sealed partial class FishNetWindow
{
    private sealed record MediaRow(MediaRecord Record, string Label) { public override string ToString() => Label; }
    private void Render()
    {
        title.Text = page; Title = "FishNet — " + page; body.Children.Clear();
        switch (page)
        {
            case "Home":
                body.Children.Add(Text("Your music, videos, photos and documents", 24));
                body.Children.Add(Text($"{library.Records.Count} catalog records · {playlists.Records.Count} playlists · {radios.Records.Count} radio stations"));
                body.Children.Add(Text("Open or import local media to begin. Playback starts only when you choose Play. Video uses FishNet’s separate native player window, with its own fullscreen controls."));
                WatchControls();
                RepairControls();
                body.Children.Add(Text("Continue watching", 22));
                foreach (var record in library.Records.Where(m => m.Kind == "Videos" && m.Position > 0).OrderByDescending(m => m.LastPlayed).Take(20))
                    body.Children.Add(Action(record.Name + " · " + Time(record.Position), () => Play(record.Path, true)));
                break;
            case "Music": case "Videos": case "Photos": case "PDF documents": RenderLibrary(); break;
            case "Internet radio": RadioPage(); break;
            case "Playlists": PlaylistPage(); break;
            case "Play queue": QueuePage(); break;
            case "Converter": ConverterPage(); break;
            case "Playback tools": case "Now playing": PlaybackPage(); break;
            case "Customize": CustomizePage(); break;
            case "Services & apps": LinksPage(); break;
            case "Podcasts": PodcastPage(); break;
        }
    }
    private static string Time(double? seconds) => seconds is double value && double.IsFinite(value) ? TimeSpan.FromSeconds(Math.Min(value, 864000)).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) : "unknown";
    private async Task OpenMedia()
    {
        var paths = await PickFiles("Open local audio, video, photo or PDF"); if (paths.Length == 0) return;
        string path = Paths.Regular(paths[0]); string kind = MediaFiles.Kind(path) ?? throw new IOException("This file extension is not supported.");
        if (library.Writable) Import([path]);
        if (kind is "Music" or "Videos") await Play(path, false);
        else await Viewer(path, kind == "Documents");
    }
    private void Import(IEnumerable<string> paths, bool render = true)
    {
        var next = library.Records.ToList(); var known = next.Select(m => m.Path).ToHashSet(StringComparer.Ordinal);
        foreach (string file in paths)
        {
            string path = Paths.Regular(file); string kind = MediaFiles.Kind(path) ?? throw new IOException("Unsupported catalog file.");
            if (known.Add(path)) next.Add(new(Guid.NewGuid().ToString("N"), path, Path.GetFileNameWithoutExtension(path), kind));
        }
        library.Save(next); if (render) Render();
    }
    private async Task ImportFolder()
    {
        string? folder = await Folder(); if (folder == null) return;
        var result = await Task.Run(() => MediaFiles.Scan(folder, operation!.Token), operation!.Token);
        if (!await Confirm("Import these local media references?", $"{result.Paths.Length} supported files; {result.Skipped.Length} skipped observations. Complete: {result.Complete}.\nFiles are not copied or renamed.\n\n" + string.Join("\n", result.Paths.Take(30)) + "\n\n" + string.Join("\n", result.Skipped.Take(10)))) return;
        Import(result.Paths); notice.Text = $"Imported references. Folder coverage {(result.Complete ? "complete within supported bounds" : "partial")}; skipped observations: {result.Skipped.Length}.";
    }
    private void RenderLibrary()
    {
        string kind = page == "PDF documents" ? "Documents" : page;
        if (kind == "Photos") photoAlbums ??= Open<PhotoAlbum>("albums-v1.json", PhotoAlbum.Valid, 200);
        var members = kind == "Photos" && albumFilter.Length > 0 ? photoAlbums!.Records.FirstOrDefault(a => a.Id == albumFilter)?.MediaIds.ToHashSet(StringComparer.Ordinal) ?? [] : null;
        var rows = library.Records.Where(m => m.Kind == kind && (m.Name.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase) || m.Path.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)) &&
            (kind != "Photos" || (members == null || members.Contains(m.Id)) && (!screenshotFilter || m.Path.Contains("screenshot", StringComparison.OrdinalIgnoreCase) || m.Path.Contains("screen shot", StringComparison.OrdinalIgnoreCase)))).ToArray();
        var list = new ListBox { Height = 300, SelectionMode = SelectionMode.Multiple, ItemsSource = rows.Select(m => new MediaRow(m, m.Name + (File.Exists(m.Path) ? "" : " · missing") + (m.Album.Length == 0 ? "" : " · " + m.Album))).ToArray() };
        MediaRecord Selected() => list.SelectedIndex >= 0 ? rows[list.SelectedIndex] : throw new InvalidOperationException("Select a catalog record.");
        body.Children.Add(Text(rows.Length + " matching catalog records")); body.Children.Add(list);
        body.Children.Add(Actions(Action(kind is "Music" or "Videos" ? "Play selected" : "View selected", async () => { var selected = Selected(); if (kind is "Music" or "Videos") await Play(selected.Path, false); else await Viewer(selected.Path, kind == "Documents"); }),
            Action("Relink missing file…", async () =>
            {
                var selected = Selected(); if (File.Exists(selected.Path)) throw new IOException("This record's file still exists. Relink is for missing files.");
                var chosen = await PickFiles("Choose the replacement local file"); if (chosen.Length == 0) return; string replacement = Paths.Regular(chosen[0]);
                if (MediaFiles.Kind(replacement) != selected.Kind || library.Records.Any(m => m.Id != selected.Id && m.Path == replacement)) throw new IOException("Choose a replacement of the same media kind that is not already cataloged.");
                if (!await Confirm("Relink this catalog record?", selected.Path + "\n→ " + replacement + "\nNo media file is moved.")) return;
                library.Save(library.Records.Select(m => m.Id == selected.Id ? m with { Path = replacement, Name = Path.GetFileNameWithoutExtension(replacement) } : m)); Render();
            }), Action("Remove catalog reference…", async () =>
            {
                var selected = Selected(); if (!await Confirm("Remove catalog reference?", selected.Path + "\nThe media file will be kept.")) return;
                library.Save(library.Records.Where(m => m.Id != selected.Id)); Render();
            })));
        if (kind is "Music" or "Videos")
            body.Children.Add(Actions(Action("Queue matching selection", () => Do(() =>
            {
                var selection = list.SelectedItems!.Cast<MediaRow>().ToArray();
                string[] tracks = selection.Length > 0 ? selection.Select(i => i.Record.Path).ToArray() : rows.Select(m => m.Path).ToArray();
                SaveSettings(settings with { Queue = tracks, QueueIndex = -1 }); notice.Text = "Queue saved. Choose a track in Play queue to start.";
            })), Action("Resume saved position", () => Play(Selected().Path, true))));
        if (kind == "Photos") PhotoCatalogTools(rows, list);
        if (kind == "Music") TagsControls(() => Selected().Path);
    }
    private async Task Play(string path, bool resume, CancellationToken? requestedToken = null)
    {
        var token = requestedToken ?? operation?.Token ?? lifetime.Token;
        await RememberPosition(); var media = library.Records.FirstOrDefault(m => m.Path == path); playingPath = null;
        await player.PlayLocal(path, resume ? media?.Position ?? 0 : 0, token);
        await player.Volume(settings.Volume, token); await player.Speed(settings.Speed, token);
        if (settings.Output != "auto")
        { try { await player.Output(settings.Output, token); } catch (IOException) { await player.Output("auto", token); notice.Text = "Saved audio output unavailable; using the system default for this session."; } }
        playingPath = path; observed = await player.Snapshot(token);
        if (!skipSaveOnClose && library.Writable && media != null && observed.Position != null && observed.Error == null)
            library.Save(library.Records.Select(m => m.Id == media.Id ? m with { LastPlayed = DateTimeOffset.UtcNow } : m));
        playback.Text = "Playback requested: " + Path.GetFileName(path) + "\nDecoder observations appear below; codecs and output availability depend on the system.";
    }
    private Task RememberPosition()
    {
        if (!skipSaveOnClose && library.Writable && playingPath != null && observed?.Position is double position && double.IsFinite(position) && position >= 0)
            library.Save(library.Records.Select(m => m.Path == playingPath ? m with { Position = Math.Min(position, 864000) } : m));
        return Task.CompletedTask;
    }
    private async Task Poll()
    {
        if (finishingClose || polling || !player.Started) return; polling = true;
        try
        {
            if (sleepDeadline is long deadline && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline)
            { sleepDeadline = null; await player.Stop(lifetime.Token); notice.Text = "Sleep timer requested playback stop."; }
            if (operation != null || playbackAction || recordRepairRunning) return;
            var snapshot = await player.Snapshot(lifetime.Token); if (finishingClose) return; observed = snapshot;
            playback.Text = (playingPath == null ? "Native player" : Path.GetFileName(playingPath)) + $" · {Time(snapshot.Position)} / {Time(snapshot.Duration)} · " + (snapshot.Idle == true ? "idle" : snapshot.Ended == true ? "end reached" : snapshot.Paused == true ? "paused" : snapshot.Paused == false ? "unpaused" : "state unknown") + (snapshot.Error == null ? "" : "\nDecoder error: " + snapshot.Error);
            if (operation == null && !playbackAction && DateTimeOffset.UtcNow - lastHistorySave > TimeSpan.FromSeconds(15)) { await RememberPosition(); lastHistorySave = DateTimeOffset.UtcNow; }
            if (operation == null && !playbackAction && snapshot.Ended == true && playingPath != null && settings.QueueIndex >= 0 && settings.Queue != null && settings.QueueIndex < settings.Queue.Length && settings.Queue[settings.QueueIndex] == playingPath)
                await Guard(() => Advance(1));
        }
        catch (Exception e) { if (!finishingClose) notice.Text = "Playback observation unavailable: " + e.Message; }
        finally { polling = false; }
    }
    private async Task Advance(int direction, CancellationToken? requestedToken = null)
    {
        var queue = settings.Queue ?? []; if (queue.Length == 0) throw new IOException("The play queue is empty.");
        int index = settings.QueueIndex;
        for (int tried = 0; tried < queue.Length; tried++)
        {
            index += direction;
            if (index < 0 || index >= queue.Length) { if (!settings.Repeat) { playingPath = null; notice.Text = "End of queue."; return; } index = index < 0 ? queue.Length - 1 : 0; }
            if (!File.Exists(queue[index])) continue;
            SaveSettings(settings with { QueueIndex = index }); await Play(queue[index], false, requestedToken); return;
        }
        throw new IOException("No available local queue tracks were observed.");
    }
    private void QueuePage()
    {
        string[] queue = settings.Queue ?? []; var list = new ListBox { Height = 300, ItemsSource = queue.Select((p, i) => (i == settings.QueueIndex ? "▶ " : "") + Path.GetFileName(p) + (File.Exists(p) ? "" : " · missing")).ToArray() };
        body.Children.Add(Text("Queue restores as a list; playback never starts automatically.")); body.Children.Add(list);
        body.Children.Add(Actions(Action("Play selected", async () => { int i = list.SelectedIndex; if (i < 0) throw new IOException("Select a track."); SaveSettings(settings with { QueueIndex = i }); await Play(queue[i], false); }),
            Action("Remove selected", () => Do(() => { int i = list.SelectedIndex; if (i < 0) throw new IOException("Select a track."); SaveSettings(settings with { Queue = queue.Where((_, n) => n != i).ToArray(), QueueIndex = -1 }); Render(); })),
            Action("Move selected up", () => Do(() => { int i = list.SelectedIndex; if (i <= 0) throw new IOException("Select a track below the first row."); (queue[i], queue[i - 1]) = (queue[i - 1], queue[i]); SaveSettings(settings with { Queue = queue, QueueIndex = -1 }); Render(); })),
            Action("Clear queue…", async () => { if (!await Confirm("Clear saved queue?", "Media files and playlists will be kept.")) return; SaveSettings(settings with { Queue = [], QueueIndex = -1 }); Render(); })));
    }
}
