using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using FishNet.Linux.Core;
using FileOrganizer;
using System.Globalization;

namespace FishNet.Linux;

public sealed partial class FishNetWindow
{
    private string albumFilter = "";
    private bool screenshotFilter;
    private Section<PhotoAlbum>? photoAlbums;
    private sealed record AlbumChoice(string Id, string Name) { public override string ToString() => Name; }
    private void PhotoCatalogTools(MediaRecord[] rows, ListBox list)
    {
        photoAlbums ??= Open<PhotoAlbum>("albums-v1.json", PhotoAlbum.Valid, 200);
        var choices = new[] { new AlbumChoice("", "All photos") }.Concat(photoAlbums.Records.OrderBy(a => a.Name, StringComparer.Ordinal).Select(a => new AlbumChoice(a.Id, a.Name))).ToArray();
        var albums = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(a => a.Id == albumFilter) ?? choices[0], MinWidth = 180 };
        var screenshots = new CheckBox { Content = "Screenshot filenames/folders only", IsChecked = screenshotFilter }; var album = Input("Album name", 100);
        body.Children.Add(Text(photoAlbums.Warning ?? "A photo can belong to more than one album; removing an album keeps catalog records and files."));
        body.Children.Add(Actions(albums, screenshots, Action("Apply photo filters", () => Do(() => { albumFilter = (albums.SelectedItem as AlbumChoice)?.Id ?? ""; screenshotFilter = screenshots.IsChecked == true; Render(); }))));
        body.Children.Add(album);
        PhotoAlbum SelectedAlbum() => albums.SelectedItem is AlbumChoice { Id.Length: > 0 } chosen ? photoAlbums.Records.First(a => a.Id == chosen.Id) : throw new IOException("Select a named album.");
        string[] SelectedIds() { var ids = list.SelectedItems!.Cast<MediaRow>().Select(r => r.Record.Id).ToArray(); return ids.Length > 0 ? ids : throw new IOException("Select one or more photos."); }
        body.Children.Add(Actions(Action("Create album", () => Do(() =>
            { string name = album.Text?.Trim() ?? ""; if (photoAlbums.Records.Any(a => a.Name == name)) throw new IOException("Choose a unique album name."); photoAlbums.Save(photoAlbums.Records.Append(new(Guid.NewGuid().ToString("N"), name, []))); Render(); })),
            Action("Rename selected album", () => Do(() => { var selected = SelectedAlbum(); string name = album.Text?.Trim() ?? ""; if (photoAlbums.Records.Any(a => a.Id != selected.Id && a.Name == name)) throw new IOException("Choose a unique album name."); photoAlbums.Save(photoAlbums.Records.Select(a => a.Id == selected.Id ? a with { Name = name } : a)); Render(); })),
            Action("Add selected photos to album", () => Do(() => { var selected = SelectedAlbum(); var ids = SelectedIds(); photoAlbums.Save(photoAlbums.Records.Select(a => a.Id == selected.Id ? a with { MediaIds = a.MediaIds.Concat(ids).Distinct(StringComparer.Ordinal).ToArray() } : a)); Render(); })),
            Action("Remove selected photos from album", () => Do(() => { var selected = SelectedAlbum(); var ids = SelectedIds().ToHashSet(StringComparer.Ordinal); photoAlbums.Save(photoAlbums.Records.Select(a => a.Id == selected.Id ? a with { MediaIds = a.MediaIds.Where(id => !ids.Contains(id)).ToArray() } : a)); Render(); })),
            Action("Remove selected album…", async () => { var selected = SelectedAlbum(); if (!await Confirm("Remove album record?", selected.Name + "\nCatalog records and original files will be kept.")) return; photoAlbums.Save(photoAlbums.Records.Where(a => a.Id != selected.Id)); if (albumFilter == selected.Id) albumFilter = ""; Render(); }),
            Action("Slideshow matching photos", () => Slideshow(rows.Select(m => m.Path).ToArray())),
            Action("Compare matching photo contents", async () =>
            {
                var report = await FileComparison.CompareAsync(rows.Select(m => m.Path), operation!.Token, limits: new ComparisonLimits(10000, 64L * 1024 * 1024, 2L * 1024 * 1024 * 1024));
                var dialog = new Window { Title = "Photo content comparison", Width = 860, Height = 600, MinWidth = 480, MinHeight = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                DialogKeys(dialog);
                var panel = new DockPanel { Margin = new Thickness(20), LastChildFill = true }; var export = new Button { Content = "Save new comparison JSON…" }; var result = Text(""); bool exporting = false, closeAfterExport = false;
                using var exportWork = CancellationTokenSource.CreateLinkedTokenSource(operation.Token);
                export.Click += async (_, _) =>
                {
                    if (exporting) return; exporting = true; export.IsEnabled = false;
                    try
                    {
                        var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save a new comparison report", SuggestedFileName = "photo-comparison.json", DefaultExtension = "json" });
                        if (file == null) return; string path = file.TryGetLocalPath() ?? throw new IOException("Choose a local path.");
                        await FileComparison.ExportNewAsync(path, report, [profile, AppContext.BaseDirectory], exportWork.Token); result.Text = "New report saved. It includes local paths; review before sharing.";
                    }
                    catch (Exception e) { result.Text = e.Message; }
                    finally { exporting = false; export.IsEnabled = true; if (closeAfterExport) dialog.Close(); }
                };
                var footer = new StackPanel { Spacing = 8 }; footer.Children.Add(export); footer.Children.Add(result); DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
                panel.Children.Add(new ScrollViewer { Content = Text($"Matching groups: {report.Groups.Length}; skipped paths: {report.SkippedPaths}; complete: {report.Complete}\n{report.Coverage}\n\n" + string.Join("\n\n", report.Groups.Take(50).Select(g => string.Join("\n", g.Paths.Take(8)))) + "\nThe new-file export contains full details. No files are deleted or uploaded.") }); dialog.Content = panel;
                dialog.Closing += (_, e) => { if (exporting) { e.Cancel = true; closeAfterExport = true; exportWork.Cancel(); } };
                using var cancel = operation.Token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => dialog.Close())); await dialog.ShowDialog(this);
            })));
    }
    private async Task Slideshow(string[] paths)
    {
        if (paths.Length == 0) throw new IOException("No matching photos.");
        var dialog = new Window { Title = "FishNet slideshow", Width = 1000, Height = 760, MinWidth = 580, MinHeight = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogKeys(dialog);
        var image = new Image { Stretch = Stretch.Uniform }; var label = Text(""); var status = Text(""); Bitmap? bitmap = null;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(operation!.Token); bool busy = false, closeAfter = false, paused = false; int index = 0;
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        async Task Show(int direction)
        {
            if (busy) return; busy = true; index = (index + direction + paths.Length) % paths.Length;
            try
            {
                byte[] png = await Task.Run(() => VisualMedia.PreviewPhoto(paths[index], work.Token), work.Token); work.Token.ThrowIfCancellationRequested();
                using var stream = new MemoryStream(png); var next = new Bitmap(stream); var old = bitmap; bitmap = next; image.Source = bitmap; old?.Dispose();
                label.Text = $"{index + 1}/{paths.Length} · {Path.GetFileName(paths[index])}"; status.Text = paused ? "Paused" : "Advancing about every five seconds while this window is open.";
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { status.Text = "Photo unavailable: " + e.Message; }
            finally { busy = false; if (closeAfter) dialog.Close(); }
        }
        var previous = new Button { Content = "Previous" }; previous.Click += async (_, _) => await Show(-1);
        var next = new Button { Content = "Next" }; next.Click += async (_, _) => await Show(1);
        var pause = new Button { Content = "Pause / resume" }; pause.Click += (_, _) => { paused = !paused; status.Text = paused ? "Paused" : "Slideshow resumed."; };
        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true }; var controls = new StackPanel { Spacing = 8 }; controls.Children.Add(label); controls.Children.Add(Actions(previous, next, pause)); controls.Children.Add(status); DockPanel.SetDock(controls, Dock.Bottom); root.Children.Add(controls); root.Children.Add(image); dialog.Content = root;
        timer.Tick += async (_, _) => { if (!paused && dialog.IsVisible) await Show(1); };
        dialog.Closing += (_, e) => { timer.Stop(); if (busy) { e.Cancel = true; closeAfter = true; work.Cancel(); } };
        using var cancellation = operation.Token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (dialog.IsVisible) dialog.Close(); else work.Cancel(); }));
        try { await Show(0); work.Token.ThrowIfCancellationRequested(); timer.Start(); await dialog.ShowDialog(this); }
        finally { timer.Stop(); image.Source = null; bitmap?.Dispose(); }
    }
    private async Task Viewer(string path, bool pdf)
    {
        notice.Text = "Loading a bounded local preview…"; var token = operation!.Token;
        ProtectedPdf? protectedPdf = null; int pages = 1;
        if (pdf)
        {
            try { pages = await VisualMedia.PdfPages(path, token); }
            catch (PdfPasswordRequiredException)
            {
                var prompt = new Window { Title = "Open protected PDF", Width = 560, Height = 260, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                DialogKeys(prompt);
                var password = new TextBox { PasswordChar = '●', MaxLength = 1024, Watermark = "PDF opening password" }; Avalonia.Automation.AutomationProperties.SetName(password, "PDF opening password");
                var panel = new StackPanel { Margin = new Thickness(20), Spacing = 12 }; panel.Children.Add(Text("Password is used for this open operation only. It is not put in process arguments, profile records or password files.")); panel.Children.Add(password);
                var open = new Button { Content = "Open" }; var cancel = new Button { Content = "Cancel" }; open.Click += (_, _) => prompt.Close(true); cancel.Click += (_, _) => prompt.Close(false); panel.Children.Add(Actions(open, cancel)); prompt.Content = panel;
                using var canceled = token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => prompt.Close(false)));
                if (!await prompt.ShowDialog<bool>(this)) { password.Text = ""; return; }
                try { protectedPdf = await ProtectedPdf.Open(path, password.Text ?? "", token); pages = protectedPdf.Pages; }
                finally { password.Text = ""; }
            }
        }
        using var protectedLifetime = protectedPdf;
        PhotoInformation? information = pdf ? null : await Task.Run(() => VisualMedia.Information(path, token), token);
        var dialog = new Window { Title = Path.GetFileName(path), Width = 1000, Height = 800, MinWidth = 580, MinHeight = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogKeys(dialog);
        using var work = CancellationTokenSource.CreateLinkedTokenSource(token); bool busy = false, closeAfter = false; Bitmap? bitmap = null;
        var image = new Image { Stretch = Stretch.Uniform }; var imageScroll = new ScrollViewer { Content = image, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var detail = Text(pdf ? $"{pages} PDF pages. Opening passwords are not saved. Decrypted PDF buffers are cleared on close; rendered page previews use private temporary files." : $"Oriented dimensions: {information!.Width} × {information.Height}; frames: {information.Frames}; bytes: {information.Bytes}. Preview shows the first frame, scaled to at most 2048 pixels.");
        var status = Text(""); var zoom = new Slider { Minimum = 0.25, Maximum = 3, Value = 1, MinWidth = 180, MaxWidth = 320 }; var pageNumber = new NumericUpDown { Minimum = 1, Maximum = pages, Value = 1, Increment = 1, MinWidth = 90 };
        var controls = new StackPanel { Spacing = 8 }; var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        var closePreview = new Button { Content = "Close preview" }; closePreview.Click += (_, _) => dialog.Close(); controls.Children.Add(closePreview);
        dialog.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => closePreview.Focus());
        async Task Local(Func<Task> run)
        {
            if (busy) return; busy = true; controls.IsEnabled = false;
            try { await run(); }
            catch (OperationCanceledException) { status.Text = "Canceled."; }
            catch (Exception e) { status.Text = e.Message; }
            finally { busy = false; controls.IsEnabled = true; if (closeAfter) dialog.Close(); }
        }
        Button Button(string label, Func<Task> run) { var b = new Button { Content = label }; b.Click += async (_, _) => await Local(run); return b; }
        void SizeImage()
        { if (bitmap != null) { double width = Math.Min(760, bitmap.Size.Width) * zoom.Value; image.Width = width; image.Height = width * bitmap.Size.Height / bitmap.Size.Width; } }
        async Task RenderImage()
        {
            byte[] png = pdf ? protectedPdf != null ? await protectedPdf.Preview((int)(pageNumber.Value ?? 1), work.Token) : await VisualMedia.PreviewPdf(path, (int)(pageNumber.Value ?? 1), work.Token) : await Task.Run(() => VisualMedia.PreviewPhoto(path, work.Token), work.Token);
            work.Token.ThrowIfCancellationRequested(); using var bytes = new MemoryStream(png); var next = new Bitmap(bytes); var previous = bitmap; bitmap = next; image.Source = bitmap; previous?.Dispose(); SizeImage();
            status.Text = pdf ? "Rendered page " + pageNumber.Value + " of " + pages : "Local preview rendered.";
        }
        zoom.ValueChanged += (_, _) => SizeImage(); controls.Children.Add(detail); controls.Children.Add(Actions(Text("Zoom relative to fit preview"), zoom));
        if (pdf)
            controls.Children.Add(Actions(pageNumber, Button("Render page", RenderImage), Button("Previous page", async () => { pageNumber.Value = Math.Max(1, (pageNumber.Value ?? 1) - 1); await RenderImage(); }), Button("Next page", async () => { pageNumber.Value = Math.Min(pages, (pageNumber.Value ?? 1) + 1); await RenderImage(); })));
        else
        {
            var x = Input("Crop X", 10); x.Text = "0"; var y = Input("Crop Y", 10); y.Text = "0"; var width = Input("Crop width (0 = full)", 10); width.Text = "0"; var height = Input("Crop height (0 = full)", 10); height.Text = "0";
            var turns = new ComboBox { ItemsSource = new[] { "0°", "90°", "180°", "270°" }, SelectedIndex = 0, MinWidth = 100 }; var brightness = new Slider { Minimum = -100, Maximum = 100, Value = 0, MinWidth = 160, MaxWidth = 300 };
            var format = new ComboBox { ItemsSource = new[] { "PNG", "JPEG" }, SelectedIndex = 0, MinWidth = 100 };
            controls.Children.Add(Text("Export edits a new copy and omits source EXIF/GPS metadata. Editing supports up to 16 megapixels."));
            var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 8 }; foreach (var (control, i) in new[] { x, y, width, height }.Select((c, i) => (c, i))) { Grid.SetColumn(control, i); fields.Children.Add(control); } controls.Children.Add(fields);
            controls.Children.Add(Actions(turns, Text("Brightness"), brightness, format, Button("Export new edited copy…", async () =>
            {
                int Read(TextBox field) => int.TryParse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : throw new IOException("Enter nonnegative integer crop values.");
                string extension = format.SelectedIndex == 0 ? "png" : "jpg";
                var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Export a new photo copy", SuggestedFileName = "photo-copy." + extension, DefaultExtension = extension }); if (file == null) return;
                string target = file.TryGetLocalPath() ?? throw new IOException("Choose a local destination.");
                var edit = new PhotoEdit(turns.SelectedIndex, Read(x), Read(y), Read(width), Read(height), (int)brightness.Value);
                await Task.Run(() => VisualMedia.ExportPhoto(path, target, edit, [profile, AppContext.BaseDirectory], work.Token), work.Token);
                status.Text = "New photo copy exported; original retained and source metadata omitted.";
            })));
        }
        controls.Children.Add(status); var controlScroll = new ScrollViewer { Content = controls, MaxHeight = 340 }; DockPanel.SetDock(controlScroll, Dock.Top); root.Children.Add(controlScroll); root.Children.Add(imageScroll); dialog.Content = root;
        dialog.Closing += (_, e) => { if (busy) { e.Cancel = true; closeAfter = true; work.Cancel(); } };
        dialog.Closed += (_, _) => { image.Source = null; bitmap?.Dispose(); bitmap = null; };
        using var cancellation = token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (dialog.IsVisible) dialog.Close(); else work.Cancel(); }));
        try { await RenderImage(); await dialog.ShowDialog(this); notice.Text = "Local preview closed."; }
        finally { image.Source = null; bitmap?.Dispose(); bitmap = null; }
    }
    private void TagsControls(Func<string> selected)
    {
        var titleField = Input("MP3 title", 2000); var artist = Input("Artist", 2000); var album = Input("Album", 2000); var year = Input("Year (0 clears)", 4); var track = Input("Track (0 clears)", 5); var cover = Input("Optional replacement PNG/JPEG cover"); cover.IsReadOnly = true;
        var artwork = new Image { Height = 160, MaxWidth = 260, Stretch = Stretch.Uniform };
        TagReview? review = null; string? reviewedPath = null;
        body.Children.Add(Text("MP3 metadata", 22)); body.Children.Add(artwork); foreach (var c in new Control[] { titleField, artist, album, year, track, cover }) body.Children.Add(c);
        body.Children.Add(Actions(Action("Load selected MP3 tags", async () =>
        {
            string path = selected(); review = await Task.Run(() => AudioMetadata.Review(path), operation!.Token); reviewedPath = path;
            titleField.Text = review.Tags.Title; artist.Text = review.Tags.Artist; album.Text = review.Tags.Album; year.Text = review.Tags.Year.ToString(CultureInfo.InvariantCulture); track.Text = review.Tags.Track.ToString(CultureInfo.InvariantCulture); cover.Text = "";
            byte[]? png = await Task.Run(() => AudioMetadata.CoverPreview(path, operation!.Token), operation.Token);
            artwork.Source = null; artworkBitmap?.Dispose(); artworkBitmap = null;
            if (png != null) { using var stream = new MemoryStream(png); artworkBitmap = new Bitmap(stream); artwork.Source = artworkBitmap; }
            notice.Text = png == null ? "Tags loaded; no supported recorded PNG/JPEG artwork." : "Tags and bounded recorded artwork loaded.";
        }), Action("Choose replacement cover…", async () => { var paths = await PickFiles("Choose PNG/JPEG cover up to 8 MiB"); if (paths.Length > 0) cover.Text = paths[0]; }),
            Action("Save tags with original backup…", async () =>
            {
                if (review == null || reviewedPath == null || selected() != reviewedPath) throw new IOException("Load tags for the currently selected MP3 before editing.");
                if (playingPath == reviewedPath) throw new IOException("Close this media before replacing its metadata.");
                if (!uint.TryParse(year.Text, out uint yearValue) || !uint.TryParse(track.Text, out uint trackValue)) throw new IOException("Enter numeric year and track values; 0 clears them.");
                if (!await Confirm("Replace MP3 tags and retain the original?", reviewedPath + "\nA unique untouched-original backup is retained beside the file. Selected cover replaces existing pictures. Other tag fields are handled by the existing TagLib adapter.")) return;
                string backup = await AudioMetadata.Save(reviewedPath, new(titleField.Text ?? "", artist.Text ?? "", album.Text ?? "", yearValue, trackValue), string.IsNullOrEmpty(cover.Text) ? null : cover.Text, operation!.Token, review.Sha256);
                notice.Text = "Tags saved. Untouched-original backup: " + backup; review = null;
            })));
    }
}
