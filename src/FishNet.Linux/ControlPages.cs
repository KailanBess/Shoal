using Avalonia.Controls;
using FishNet.Linux.Core;
using System.Globalization;
using System.Text;

namespace FishNet.Linux;

public sealed partial class FishNetWindow
{
    private void RadioPage()
    {
        var rows = radios.Records.Where(s => s.Name.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        var list = new ListBox { Height = 240, ItemsSource = rows.Select(s => s.Name).ToArray() };
        var name = Input("Station name", 100); var url = Input("Direct HTTPS audio stream", 2048);
        body.Children.Add(Text("Saving a station makes no connection. Play explicitly connects through the native media backend. Codecs and provider availability may vary.")); body.Children.Add(list); body.Children.Add(name); body.Children.Add(url);
        body.Children.Add(Actions(Action("Save station", () => Do(() => { radios.Save(radios.Records.Append(new(Guid.NewGuid().ToString("N"), name.Text?.Trim() ?? "", url.Text?.Trim() ?? ""))); Render(); })),
            Action("Play selected station", async () =>
            {
                int i = list.SelectedIndex; if (i < 0) throw new IOException("Select a station."); await RememberPosition(); playingPath = null;
                await player.PlayRadio(rows[i].Url, operation!.Token); await player.Volume(settings.Volume, operation.Token); await player.Speed(settings.Speed, operation.Token);
                notice.Text = "Stream requested: " + rows[i].Name + ". Backend failures remain visible in playback observations.";
            }), Action("Remove station…", async () =>
            { int i = list.SelectedIndex; if (i < 0) throw new IOException("Select a station."); if (!await Confirm("Remove station?", rows[i].Name)) return; radios.Save(radios.Records.Where(s => s.Id != rows[i].Id)); Render(); })));
    }
    private void PlaylistPage()
    {
        var records = playlists.Records.ToArray(); var list = new ListBox { Height = 160, ItemsSource = records.Select(p => p.Name + (p.Smart ? " · smart" : "")).ToArray() };
        var name = Input("Playlist name", 100); var smart = new CheckBox { Content = "Smart playlist from library rules" };
        var contains = Input("Smart rule: name contains", 100); var folder = Input("Smart rule: absolute folder, or blank for all");
        var history = new ComboBox { ItemsSource = new[] { "Any", "Played", "Unplayed" }, SelectedIndex = 0, MinWidth = 180 }; var tracks = new ListBox { Height = 140 };
        var draft = new List<string>();
        void Refresh() => tracks.ItemsSource = draft.Select(Path.GetFileName).ToArray();
        void Read()
        {
            var selected = list.SelectedIndex >= 0 ? records[list.SelectedIndex] : null;
            name.Text = selected?.Name ?? ""; smart.IsChecked = selected?.Smart ?? false; contains.Text = selected?.NameContains ?? ""; folder.Text = selected?.Folder ?? ""; history.SelectedItem = selected?.History ?? "Any";
            draft = selected?.Tracks.ToList() ?? []; Refresh();
        }
        list.SelectionChanged += (_, _) => Read();
        foreach (var control in new Control[] { list, name, smart, contains, folder, history, Text("Manual tracks"), tracks }) body.Children.Add(control);
        body.Children.Add(Actions(Action("New playlist", () => Do(() => { list.SelectedIndex = -1; Read(); })),
            Action("Add audio files…", async () => { var chosen = await PickFiles("Add local audio files", true); foreach (string path in chosen) { Shoal.Utilities.Core.Paths.Regular(path); if (MediaFiles.Kind(path) != "Music") throw new IOException("Choose local audio tracks."); if (!draft.Contains(path, StringComparer.Ordinal)) draft.Add(path); } Refresh(); }),
            Action("Add matching library music", () => Do(() => { foreach (var media in library.Records.Where(m => m.Kind == "Music" && m.Name.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase))) if (!draft.Contains(media.Path, StringComparer.Ordinal)) draft.Add(media.Path); Refresh(); })),
            Action("Remove selected track", () => Do(() => { if (tracks.SelectedIndex < 0) throw new IOException("Select a manual track."); draft.RemoveAt(tracks.SelectedIndex); Refresh(); })),
            Action("Move track up", () => Do(() => { int i = tracks.SelectedIndex; if (i <= 0) throw new IOException("Select a track below the first row."); (draft[i], draft[i - 1]) = (draft[i - 1], draft[i]); Refresh(); tracks.SelectedIndex = i - 1; })),
            Action("Import local M3U…", async () => { var paths = await PickFiles("Import a local M3U playlist"); if (paths.Length == 0) return; var imported = MediaFiles.ReadM3u(paths[0]); if (!await Confirm("Import these local track references?", string.Join("\n", imported.Take(50)) + "\nTracks are not opened or copied.")) return; draft = imported.ToList(); Refresh(); }),
            Action("Save playlist", () => Do(() =>
            {
                int i = list.SelectedIndex; var prior = i >= 0 ? records[i] : null;
                var item = new PlaylistRecord(prior?.Id ?? Guid.NewGuid().ToString("N"), name.Text?.Trim() ?? "", smart.IsChecked == true ? [] : draft.ToArray(), contains.Text ?? "", folder.Text ?? "", history.SelectedItem as string ?? "Any", smart.IsChecked == true) { Extra = prior?.Extra };
                var next = playlists.Records.ToList(); if (i < 0) next.Add(item); else next[i] = item; playlists.Save(next); Render(); notice.Text = "Playlist saved. Media files were not changed.";
            })), Action("Queue saved playlist", () => Do(() =>
            { int i = list.SelectedIndex; if (i < 0) throw new IOException("Select a saved playlist."); SaveSettings(settings with { Queue = records[i].Resolve(library.Records), QueueIndex = -1 }); notice.Text = "Playlist copied to the queue. Choose a track to start."; })),
            Action("Export saved M3U…", async () =>
            {
                int i = list.SelectedIndex; if (i < 0) throw new IOException("Select a saved playlist."); string[] paths = records[i].Resolve(library.Records);
                if (paths.Any(p => p.Contains('\n') || p.Contains('\r'))) throw new IOException("A path cannot be represented safely in M3U.");
                string? output = await SavePath("Save a new local playlist", "playlist.m3u", "m3u"); if (output == null) return;
                if (Path.GetExtension(output).ToLowerInvariant() is not (".m3u" or ".m3u8")) throw new IOException("Choose an M3U/M3U8 filename.");
                await MediaFiles.ExportNew(output, Encoding.UTF8.GetBytes("#EXTM3U\n" + string.Join("\n", paths) + "\n"), [profile, AppContext.BaseDirectory], operation!.Token); notice.Text = "New playlist exported.";
            }), Action("Remove saved playlist…", async () =>
            { int i = list.SelectedIndex; if (i < 0) throw new IOException("Select a saved playlist."); if (!await Confirm("Remove playlist record?", records[i].Name + "\nMedia files will be kept.")) return; playlists.Save(playlists.Records.Where(p => p.Id != records[i].Id)); Render(); })));
    }
    private void PlaybackPage()
    {
        body.Children.Add(Text("Local audio/video uses FishNet’s native player window. Closing media stops this app’s playback only. A decoder response is not a physical speaker/output test."));
        var seek = Input("Seek position in seconds", 20); var volume = new Slider { Minimum = 0, Maximum = 100, Value = settings.Volume }; var speed = new NumericUpDown { Minimum = 0.25m, Maximum = 3, Increment = 0.25m, Value = (decimal)settings.Speed };
        var outputs = new ComboBox { MinWidth = 260, ItemsSource = new[] { "System default" }, SelectedIndex = 0 }; AudioDevice[] devices = [new("auto", "System default")];
        var repeat = new CheckBox { Content = "Repeat saved queue", IsChecked = settings.Repeat }; var minutes = Input("Sleep timer in minutes (1–240)", 3);
        foreach (var control in new Control[] { Text("Volume"), volume, Text("Playback speed"), speed, Text("Audio output"), outputs, repeat, seek, minutes }) body.Children.Add(control);
        body.Children.Add(Actions(Action("Seek", async () => { if (!double.TryParse(seek.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double position)) throw new IOException("Enter a finite number of seconds."); if (observed?.Duration is double duration && position > duration) throw new IOException("Seek position exceeds observed duration."); await player.Seek(position, operation!.Token); notice.Text = "Seek requested; the observed playback clock will update."; }),
            Action("Refresh audio outputs", async () => { devices = await player.Devices(operation!.Token); outputs.ItemsSource = devices.Select(d => d.Description).ToArray(); int index = Array.FindIndex(devices, d => d.Name == settings.Output); outputs.SelectedIndex = index >= 0 ? index : Array.FindIndex(devices, d => d.Name == "auto"); }),
            Action("Apply playback preferences", async () =>
            {
                if (outputs.SelectedIndex < 0) throw new IOException("Select an available output."); var next = settings with { Volume = volume.Value, Speed = (double)(speed.Value ?? 1), Output = devices[outputs.SelectedIndex].Name, Repeat = repeat.IsChecked == true };
                SaveSettings(next); if (player.Started) { await player.Volume(next.Volume, operation!.Token); await player.Speed(next.Speed, operation.Token); await player.Output(next.Output, operation.Token); } notice.Text = "Playback preferences saved.";
            }), Action("Load SRT/VTT subtitles…", async () => { var selected = await PickFiles("Choose local subtitles"); if (selected.Length > 0) await player.Subtitle(selected[0], operation!.Token); }),
            Action("Start sleep timer", () => Do(() => { if (!int.TryParse(minutes.Text, out int count) || count is < 1 or > 240) throw new IOException("Enter 1–240 minutes."); sleepDeadline = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(count * 60d * System.Diagnostics.Stopwatch.Frequency); notice.Text = "Sleep timer set for " + count + " minutes in this session."; })),
            Action("Cancel sleep timer", () => Do(() => { sleepDeadline = null; notice.Text = "Sleep timer canceled."; }))));
    }
    private void CustomizePage()
    {
        var background = new ComboBox { ItemsSource = new[] { "Ocean", "Midnight", "Slate" }, SelectedItem = settings.Background, MinWidth = 220 };
        var accent = new ComboBox { ItemsSource = new[] { "Mint", "Blue", "Coral" }, SelectedItem = settings.Accent, MinWidth = 220 }; var compact = new CheckBox { Content = "Compact spacing", IsChecked = settings.Compact };
        body.Children.Add(Text("Appearance changes stay local to FishNet. Program updates are owned by Shoal’s package manager.")); body.Children.Add(background); body.Children.Add(accent); body.Children.Add(compact);
        body.Children.Add(Text("Keyboard: Ctrl+Page Down / Ctrl+Page Up switch sections; Tab moves between controls. Playback buttons stay available during conversion/download operations."));
        body.Children.Add(Action("Apply appearance", () => Do(() => { SaveSettings(settings with { Background = background.SelectedItem as string ?? "Ocean", Accent = accent.SelectedItem as string ?? "Mint", Compact = compact.IsChecked == true }); ApplyAppearance(); notice.Text = "Appearance saved."; })));
        body.Children.Add(Action("Review local activity…", ReviewActivity));
        body.Children.Add(corner.Option());
    }
}
