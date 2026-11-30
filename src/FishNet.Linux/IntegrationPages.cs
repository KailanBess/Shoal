using Avalonia.Controls;
using FishNet.Linux.Core;
using Shoal.Utilities.Core;
using System.Diagnostics;

namespace FishNet.Linux;

public sealed partial class FishNetWindow
{
    private Section<LinkRecord>? linked;
    private Section<ConversionJob>? jobs;
    private Section<PodcastFeed>? feeds;
    private Section<PodcastEpisode>? episodes;
    private void RecordJob(ConversionJob value)
    {
        if (jobs == null) throw new IOException("Conversion history is unavailable.");
        jobs.Save(jobs.Records.Any(j => j.Id == value.Id) ? jobs.Records.Select(j => j.Id == value.Id ? value : j) : jobs.Records.Append(value));
    }
    private async Task<ConversionResult> RunJob(ConversionJob job)
    {
        RecordJob(job with { State = "Running" });
        try
        {
            var converted = await MediaConversion.Convert(job.Source, job.Destination, Enum.Parse<MediaFormat>(job.Format), [profile, AppContext.BaseDirectory], operation!.Token);
            RecordJob(job with { State = "Completed", Sha256 = converted.Sha256 }); return converted;
        }
        catch (Exception) { RecordJob(job with { State = operation!.IsCancellationRequested ? "Canceled" : "Failed" }); throw; }
    }
    private void ConverterPage()
    {
        jobs ??= Open<ConversionJob>("conversion-v1.json", ConversionJob.Valid, 1000);
        var source = Input("Source audio/video file"); source.IsReadOnly = true; var output = Input("New output file"); output.IsReadOnly = true;
        var format = new ComboBox { ItemsSource = Enum.GetNames<MediaFormat>(), SelectedIndex = 0, MinWidth = 180 };
        var prior = jobs.Records.ToArray(); var history = new ListBox { Height = 170, ItemsSource = prior.Select(j => j.State + " · " + Path.GetFileName(j.Destination)).ToArray() };
        body.Children.Add(Text("Source files are read only. A new output is published after native conversion and stream verification. Existing outputs are never overwritten. Limits: 512 MiB source, 1 GiB output and 30 minutes per attempt."));
        body.Children.Add(Text(jobs.Warning ?? "Recorded Running attempts from an earlier session have no verified completion. Review both paths before retrying; nothing resumes automatically. Cancel stops the current batch and retains remaining Queued items for explicit review."));
        foreach (var control in new Control[] { source, format, output, history }) body.Children.Add(control);
        body.Children.Add(Actions(Action("Choose source…", async () => { var chosen = await PickFiles("Choose local audio/video source"); if (chosen.Length > 0) source.Text = Paths.Regular(chosen[0]); }),
            Action("Choose new output…", async () => { var selected = Enum.Parse<MediaFormat>(format.SelectedItem as string ?? "Wav"); var path = await SavePath("Choose a new conversion output", "converted" + MediaConversion.Extension(selected), MediaConversion.Extension(selected).TrimStart('.')); if (path != null) output.Text = path; }),
            Action("Load recorded paths for review", () => Do(() => { if (history.SelectedIndex < 0) throw new IOException("Select a recorded attempt."); var selected = prior[history.SelectedIndex]; source.Text = selected.Source; output.Text = selected.Destination; format.SelectedItem = selected.Format; notice.Text = "Recorded paths loaded. Inspect existing files and choose a new output before retrying."; })),
            Action("Add reviewed job to queue", () => Do(() =>
            {
                if (jobs.Records.Count(j => j.State == "Queued") >= 100) throw new IOException("At most 100 pending jobs are supported.");
                var selected = Enum.Parse<MediaFormat>(format.SelectedItem as string ?? "Wav"); var paths = MediaConversion.Review(source.Text ?? "", output.Text ?? "", selected, [profile, AppContext.BaseDirectory]);
                if (jobs.Records.Any(j => j.State is "Queued" or "Running" && j.Destination == paths.Destination)) throw new IOException("A pending attempt already targets that destination.");
                RecordJob(new(Guid.NewGuid().ToString("N"), paths.Source, paths.Destination, selected.ToString(), "Queued", DateTimeOffset.UtcNow)); Render(); notice.Text = "Job queued without opening the converter. Choose Run pending queue to start.";
            })),
            Action("Run pending queue…", async () =>
            {
                var pending = jobs.Records.Where(j => j.State == "Queued").ToArray(); if (pending.Length == 0) throw new IOException("No pending queued jobs.");
                if (!await Confirm("Run these queued conversions?", string.Join("\n\n", pending.Select(j => j.Source + "\n→ " + j.Destination + " · " + j.Format)) + "\nSources are preserved. Existing destinations are refused. Cancel leaves later jobs Queued.")) return;
                int completed = 0; var failures = new List<string>();
                try
                {
                    foreach (var job in pending)
                    {
                        operation!.Token.ThrowIfCancellationRequested();
                        try { await RunJob(job); completed++; }
                        catch (Exception e) when (!operation.IsCancellationRequested) { failures.Add(Path.GetFileName(job.Destination) + ": " + e.Message); }
                    }
                    notice.Text = $"Batch completed {completed}/{pending.Length}; failed attempts: {failures.Count}.\n" + string.Join("\n", failures);
                }
                finally { Render(); }
            }),
            Action("Remove recorded attempt…", async () => { if (history.SelectedIndex < 0) throw new IOException("Select a recorded attempt."); var selected = prior[history.SelectedIndex]; if (!await Confirm("Remove this record?", selected.Source + "\n" + selected.Destination + "\nOnly the attempt record is removed. Files and any unrelated processes are kept.")) return; jobs.Save(jobs.Records.Where(j => j.Id != selected.Id)); Render(); }),
            Action("Convert to new file…", async () =>
            {
                string input = source.Text ?? "", target = output.Text ?? ""; var selected = Enum.Parse<MediaFormat>(format.SelectedItem as string ?? "Wav");
                if (!await Confirm("Convert this media to a new file?", input + "\n→ " + target + "\nFormat: " + selected + "\nOriginal and prior destination bytes are preserved.")) return;
                var job = new ConversionJob(Guid.NewGuid().ToString("N"), input, target, selected.ToString(), "Queued", DateTimeOffset.UtcNow);
                try
                {
                    var converted = await RunJob(job); notice.Text = $"Converted output verified: {converted.Bytes} bytes, duration {Time(converted.Duration)}. Source kept.";
                }
                finally { Render(); }
            })));
    }
    private void LinksPage()
    {
        linked ??= Open<LinkRecord>("links-v1.json", LinkRecord.Valid, 1000);
        var rows = linked.Records.Where(l => l.Name.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase) || l.Collection.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        var browsers = linked.Records.Where(l => l.Kind == "Browser").ToArray(); var list = new ListBox { Height = 170, ItemsSource = rows.Select(l => l.Name + " · " + l.Collection).ToArray() };
        var name = Input("Link name", 100); var kind = new ComboBox { ItemsSource = new[] { "App", "Browser", "Website" }, SelectedIndex = 0, MinWidth = 180 };
        var target = Input("Absolute executable path or HTTPS website"); var collection = Input("Collection", 100); collection.Text = "Favorites";
        var browser = new ComboBox { ItemsSource = browsers.Select(b => b.Name).ToArray(), MinWidth = 220 };
        list.SelectionChanged += (_, _) =>
        { var chosen = list.SelectedIndex >= 0 ? rows[list.SelectedIndex] : null; name.Text = chosen?.Name ?? ""; kind.SelectedItem = chosen?.Kind ?? "App"; target.Text = chosen?.Target ?? ""; collection.Text = chosen?.Collection ?? "Favorites"; browser.SelectedIndex = Array.FindIndex(browsers, b => b.Id == chosen?.BrowserId); };
        body.Children.Add(Text("Links launch external apps or a selected browser. They do not import accounts, embed services, install software or grant subscription access.")); body.Children.Add(Text(linked.Warning ?? ""));
        foreach (var control in new Control[] { list, name, kind, target, collection, Text("Browser for website links"), browser }) body.Children.Add(control);
        body.Children.Add(Actions(Action("New link", () => Do(() => { list.SelectedIndex = -1; name.Text = target.Text = ""; })),
            Action("Choose executable…", async () => { var chosen = await PickFiles("Choose a trusted Linux executable"); if (chosen.Length > 0) target.Text = Paths.Regular(chosen[0]); }),
            Action("Save link", () => Do(() =>
            {
                var previous = list.SelectedIndex >= 0 ? rows[list.SelectedIndex] : null; string selectedKind = kind.SelectedItem as string ?? "App";
                if (previous?.Kind == "Browser" && selectedKind != "Browser" && linked.Records.Any(l => l.BrowserId == previous.Id)) throw new IOException("Website links still reference this browser. Update those links first.");
                var link = new LinkRecord(previous?.Id ?? Guid.NewGuid().ToString("N"), name.Text?.Trim() ?? "", selectedKind, target.Text?.Trim() ?? "", collection.Text?.Trim() ?? "", selectedKind == "Website" && browser.SelectedIndex >= 0 ? browsers[browser.SelectedIndex].Id : null) { Extra = previous?.Extra };
                linked.Save(previous == null ? linked.Records.Append(link) : linked.Records.Select(l => l.Id == previous.Id ? link : l)); Render();
            })), Action("Review and open selected…", async () =>
            {
                if (list.SelectedIndex < 0) throw new IOException("Select a saved link."); var selected = rows[list.SelectedIndex];
                string executable = selected.Kind == "Website" ? linked.Records.FirstOrDefault(l => l.Id == selected.BrowserId && l.Kind == "Browser")?.Target ?? throw new IOException("The selected browser is unavailable.") : selected.Target;
                string[] args = selected.Kind == "Website" ? [MediaFiles.Https(selected.Target).AbsoluteUri] : [];
                var start = new WorkspaceApp(executable, args).ReviewLaunch();
                if (!await Confirm("Open " + selected.Name + "?", executable + (args.Length == 0 ? "" : "\n" + args[0]))) return;
                using var process = Process.Start(start); notice.Text = process == null ? "Launch unavailable." : "Process started. This does not establish successful provider or application readiness.";
            }), Action("Remove link…", async () =>
            {
                if (list.SelectedIndex < 0) throw new IOException("Select a saved link."); var selected = rows[list.SelectedIndex];
                if (linked.Records.Any(l => l.BrowserId == selected.Id)) throw new IOException("Website links still reference this browser.");
                if (!await Confirm("Remove saved link?", selected.Name + "\nApplications and files will be kept.")) return; linked.Save(linked.Records.Where(l => l.Id != selected.Id)); Render();
            })));
        body.Children.Add(Text("Provider shortcuts — fill the form, then choose your browser and save"));
        body.Children.Add(Actions(new[] { ("Spotify", "https://open.spotify.com/"), ("YouTube", "https://www.youtube.com/"), ("SoundCloud", "https://soundcloud.com/") }.Select(p => Action(p.Item1, () => Do(() => { list.SelectedIndex = -1; name.Text = p.Item1; kind.SelectedItem = "Website"; target.Text = p.Item2; }))).Cast<Control>().ToArray()));
    }
    private void PodcastPage()
    {
        feeds ??= Open<PodcastFeed>("feeds-v1.json", PodcastFeed.Valid, 200); episodes ??= Open<PodcastEpisode>("episodes-v1.json", PodcastEpisode.Valid);
        var subscriptions = feeds.Records.ToArray(); var feedList = new ListBox { Height = 140, ItemsSource = subscriptions.Select(f => f.Name).ToArray() };
        var cached = episodes.Records.Where(e => e.Title.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)).OrderByDescending(e => e.Published).ToArray();
        var episodeList = new ListBox { Height = 200, ItemsSource = cached.Select(e => e.Title + (e.LocalPath == null ? "" : File.Exists(e.LocalPath) ? " · downloaded" : " · download missing")).ToArray() };
        var name = Input("Feed name", 100); var address = Input("HTTPS RSS feed", 2048);
        body.Children.Add(Text("Saving a feed makes no connection. Refresh and Download explicitly contact the reviewed HTTPS addresses. Cached episode lists load offline; downloaded files stay separate from app records."));
        body.Children.Add(Text(string.Join("\n", new[] { feeds.Warning, episodes.Warning }.Where(s => s != null))));
        foreach (var c in new Control[] { feedList, name, address, episodeList }) body.Children.Add(c);
        body.Children.Add(Actions(Action("Save subscription", () => Do(() => { feeds.Save(feeds.Records.Append(new(Guid.NewGuid().ToString("N"), name.Text?.Trim() ?? "", address.Text?.Trim() ?? ""))); Render(); })),
            Action("Refresh selected feed…", async () =>
            {
                if (feedList.SelectedIndex < 0) throw new IOException("Select a subscription."); var feed = subscriptions[feedList.SelectedIndex];
                if (!await Confirm("Refresh this RSS feed?", feed.Url + "\nThis sends a request to the provider and may follow up to five HTTPS redirects. Limits: 5 MiB feed, 200 enclosure entries, 30 seconds.")) return;
                var fresh = await Podcasts.Refresh(feed, operation!.Token); var next = episodes.Records.ToList();
                foreach (var episode in fresh)
                { int i = next.FindIndex(e => e.Id == episode.Id); if (i < 0) next.Add(episode); else next[i] = episode with { LocalPath = next[i].LocalPath, Extra = next[i].Extra }; }
                episodes.Save(next); Render(); notice.Text = $"Observed {fresh.Length} supported feed entries. Earlier cached/downloaded references retained; this is not a guarantee of complete provider coverage.";
            }), Action("Download selected episode…", async () =>
            {
                if (episodeList.SelectedIndex < 0) throw new IOException("Select an episode."); var episode = cached[episodeList.SelectedIndex];
                if (!await Confirm("Download this episode?", episode.Title + "\n" + episode.Url + "\nProvider bytes are saved without conversion. Limit: 256 MiB; choose a new filename outside the profile.")) return;
                string extension = Path.GetExtension(new Uri(episode.Url).AbsolutePath); if (MediaFiles.Kind("episode" + extension) != "Music") extension = ".mp3";
                string? output = await SavePath("Save a new podcast audio file", "episode" + extension, extension.TrimStart('.')); if (output == null) return;
                await Podcasts.Download(episode, output, [profile, AppContext.BaseDirectory], operation!.Token);
                episodes.Save(episodes.Records.Select(e => e.Id == episode.Id ? e with { LocalPath = output } : e)); if (library.Writable) Import([output]); Render(); notice.Text = "Downloaded provider bytes. Decoder/format acceptance is checked when played.";
            }), Action("Play downloaded episode", async () => { if (episodeList.SelectedIndex < 0 || cached[episodeList.SelectedIndex].LocalPath is not string file) throw new IOException("Select a downloaded episode."); await Play(file, false); }),
            Action("Remove subscription…", async () =>
            { if (feedList.SelectedIndex < 0) throw new IOException("Select a subscription."); var feed = subscriptions[feedList.SelectedIndex]; if (!await Confirm("Remove subscription?", feed.Name + "\nDownloaded files and cached episode references will be kept.")) return; feeds.Save(feeds.Records.Where(f => f.Id != feed.Id)); Render(); })));
    }
}
