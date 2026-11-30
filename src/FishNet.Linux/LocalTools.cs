using Avalonia.Controls;
using Avalonia.Platform.Storage;
using FishNet.Linux.Core;
using Shoal.Utilities.Core;
using System.Text.Json;

namespace FishNet.Linux;

public sealed partial class FishNetWindow
{
    private void Log(string code, string level)
    {
        try { activity.Save(activity.Records.TakeLast(499).Append(new(Guid.NewGuid().ToString("N"), code, level, DateTimeOffset.UtcNow, "0.1.0"))); }
        catch (Exception) { activityIncomplete = true; }
    }
    private void WatchControls()
    {
        var rows = watches.Records.ToArray(); var list = new ListBox { Height = 100, ItemsSource = rows.Select(w => w.Path).ToArray() };
        body.Children.Add(Text("Watched folders", 20)); body.Children.Add(list);
        body.Children.Add(Text("Saved watches check local folder references about every 90 seconds while FishNet is open. Stopping a watch keeps imported records and files. Linked entries are not followed; missing/limited coverage is reported."));
        body.Children.Add(Actions(Action("Watch a folder…", async () =>
        {
            var folder = await Folder(); if (folder == null) return; Paths.RefuseLinks(folder);
            if (watches.Records.Any(w => w.Path == folder)) throw new IOException("This folder is already watched.");
            if (!await Confirm("Watch this local media folder?", folder + "\nWhile FishNet is open, bounded scans add new media references to the catalog. Files are not copied or deleted.")) return;
            watches.Save(watches.Records.Append(new(folder))); Render();
        }), Action("Stop selected watch", () => Do(() => { if (list.SelectedIndex < 0) throw new IOException("Select a watched folder."); watches.Save(watches.Records.Where(w => w.Path != rows[list.SelectedIndex].Path)); Render(); })),
            Action("Refresh catalog display", () => Do(Render))));
    }
    private async Task ScanWatched()
    {
        if (watching || finishingClose || operation != null || !library.Writable || watches.Records.Count == 0) return; watching = true;
        try
        {
            int before = library.Records.Count, skipped = 0;
            foreach (var watch in watches.Records.ToArray())
            {
                lifetime.Token.ThrowIfCancellationRequested();
                try
                {
                    var observed = await Task.Run(() => MediaFiles.Scan(watch.Path, lifetime.Token), lifetime.Token);
                    if (finishingClose || recordRepairRunning) return; skipped += observed.Skipped.Length;
                    // Never rebuild an editor or replace its unsaved fields in the background.
                    Import(observed.Paths, false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
            }
            int added = library.Records.Count - before;
            if (added > 0 || skipped > 0) notice.Text = $"Watched folders added {added} references; unavailable/skipped observations: {skipped}. Refresh or switch sections to update displayed lists.";
            if (skipped > 0) Log("watch-coverage-partial", "Warning");
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!finishingClose) { notice.Text = "Watched-folder scan unavailable; current records were preserved."; Log("watch-scan-failed", "Warning"); } }
        finally { watching = false; }
    }
    private async Task ReviewActivity()
    {
        var snapshot = activity.Records.ToArray(); var dialog = new Window { Title = "FishNet local activity", Width = 850, Height = 600, MinWidth = 480, MinHeight = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogKeys(dialog);
        var panel = new DockPanel { Margin = new Avalonia.Thickness(20), LastChildFill = true }; var status = Text(""); var export = new Button { Content = "Export reviewed snapshot to a new JSON file…" };
        bool busy = false, closeAfter = false; using var work = CancellationTokenSource.CreateLinkedTokenSource(operation!.Token);
        export.Click += async (_, _) =>
        {
            if (busy) return; busy = true; export.IsEnabled = false;
            try
            {
                var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Export reviewed local activity", SuggestedFileName = "fishnet-activity.json", DefaultExtension = "json" }); if (file == null) return;
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, IncompleteSession = activityIncomplete, Events = snapshot.Select(e => new { e.Id, e.Code, e.Level, e.RecordedAtUtc, e.AppVersion }) }, new JsonSerializerOptions { WriteIndented = true });
                await MediaFiles.ExportNew(file.TryGetLocalPath() ?? throw new IOException("Choose a local path."), bytes, [profile, AppContext.BaseDirectory], work.Token); status.Text = "Reviewed snapshot exported. Unknown storage fields were excluded.";
            }
            catch (Exception e) { status.Text = e.Message; }
            finally { busy = false; export.IsEnabled = true; if (closeAfter) dialog.Close(); }
        };
        var footer = new StackPanel { Spacing = 8 }; footer.Children.Add(export); footer.Children.Add(status); DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
        panel.Children.Add(new ScrollViewer { Content = Text("Up to 500 local app-start/error codes and UTC timestamps; no media names/paths, URLs, exception text or accounts. Nothing is uploaded automatically. Timing still reveals app use; review before sharing.\n" + (activity.Warning ?? "") + (activityIncomplete ? "\nActivity recording is incomplete for this session." : "") + "\n\n" + string.Join("\n", snapshot.Select(e => $"{e.RecordedAtUtc:O} · {e.Level} · {e.Code} · {e.AppVersion}"))) }); dialog.Content = panel;
        dialog.Closing += (_, e) => { if (busy) { e.Cancel = true; closeAfter = true; work.Cancel(); } };
        using var cancellation = operation.Token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => dialog.Close())); await dialog.ShowDialog(this);
    }
}
