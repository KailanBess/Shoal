using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Shoal.Utilities.Core;
using FileOrganizer;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shoal.Utilities;

public sealed record FolderBookmark(string Path)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed partial class UtilityWindow
{
    private sealed record BrowserEntry(string Path, string Name, string Kind, bool Folder, bool Regular)
    { public override string ToString() => Name + "  ·  " + Kind; }
    private void Organizer()
    {
        var bookmarks = Store<FolderBookmark>("bookmarks-v1.json", b => b.Path != null && b.Path.Length <= 4096 && Path.IsPathFullyQualified(b.Path), 200);
        var selectedFiles = new List<string>(); FileMove[] plan = []; FileMove[] undo = []; FileComparisonReport? comparison = null;
        var files = new ListBox { Height = 130, SelectionMode = SelectionMode.Multiple };
        var review = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 180 };
        var prefix = Input("Rename prefix — leave blank for move only", 100); var destination = Input("Move destination — leave blank to rename in place");
        var browserTabs = new TabControl { Height = 360 }; var tabs = new List<TabItem>(); var bookmarkList = new ComboBox { MinWidth = 260, MaxWidth = 500 };
        string currentFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        void ReloadFiles() { files.ItemsSource = selectedFiles.ToArray(); plan = []; comparison = null; review.Text = "Selection changed. Review a new plan before Apply."; }
        void ReloadBookmarks() => bookmarkList.ItemsSource = bookmarks.Records.Select(b => b.Path).ToArray();
        void AddFiles(IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                string full = Paths.Regular(path);
                foreach (string root in new[] { profile, AppContext.BaseDirectory })
                {
                    string protectedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                    if (full == protectedRoot || full.StartsWith(protectedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new IOException("Choose source files outside this utility's program and profile folders.");
                }
                if (!selectedFiles.Contains(full, StringComparer.Ordinal)) selectedFiles.Add(full);
            }
            if (selectedFiles.Count > 10000) { selectedFiles.RemoveRange(10000, selectedFiles.Count - 10000); status.Text = "Selection limited to 10,000 paths."; }
            ReloadFiles();
        }
        void NewFolder(string initial)
        {
            if (tabs.Count >= 8) throw new InvalidOperationException("Close a folder tab before opening another; limit: eight tabs.");
            var path = Input("Folder path"); path.Text = initial; var filter = Input("Filter entry names");
            var listing = new ListBox { Height = 155, SelectionMode = SelectionMode.Multiple };
            var coverage = Text(""); var entries = new List<BrowserEntry>(); string observedFolder = initial;
            var tab = new TabItem { Header = Path.GetFileName(initial) is { Length: > 0 } initialName ? initialName : initial };
            void Filter() => listing.ItemsSource = entries.Where(e => e.Name.Contains(filter.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
            async Task Browse()
            {
                string folder = Path.GetFullPath(path.Text ?? ""); Paths.RefuseLinks(folder);
                var result = await Task.Run(() =>
                {
                    var list = new List<BrowserEntry>();
                    foreach (var file in Directory.EnumerateFileSystemEntries(folder).Take(10001))
                    {
                        operation?.Token.ThrowIfCancellationRequested();
                        try
                        {
                            var a = File.GetAttributes(file); bool link = (a & FileAttributes.ReparsePoint) != 0;
                            bool directory = (a & FileAttributes.Directory) != 0; bool regular = false;
                            if (!directory && !link) { try { Paths.Regular(file); regular = true; } catch (IOException) { } }
                            list.Add(new(file, Path.GetFileName(file), link ? "Linked entry (not followed)" : directory ? "Folder" : regular ? "File" : "Special/unavailable entry", directory && !link, regular));
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { list.Add(new(file, Path.GetFileName(file), "Metadata unavailable", false, false)); }
                    }
                    return list;
                });
                bool limited = result.Count > 10000; entries = result.Take(10000).OrderBy(e => e.Name, StringComparer.Ordinal).ToList(); observedFolder = currentFolder = folder;
                tab.Header = Path.GetFileName(folder) is { Length: > 0 } label ? label : folder;
                path.Text = folder; Filter(); coverage.Text = limited ? "Partial listing: entry limit reached. Immediate entries only." : "Immediate entries only; linked paths are not followed. Files may change after this observation.";
            }
            filter.TextChanged += (_, _) => Filter();
            var content = new StackPanel { Spacing = 6 };
            content.Children.Add(path); content.Children.Add(filter);
            content.Children.Add(Actions(Action("Browse", Browse), Action("Up", async () => { path.Text = Path.GetDirectoryName(observedFolder) ?? observedFolder; await Browse(); }),
                Action("Open selected folder", async () => { if (listing.SelectedItem is not BrowserEntry { Folder: true } entry) throw new InvalidOperationException("Select a normal folder."); path.Text = entry.Path; await Browse(); }),
                Action("Add selected files to operations", () => Do(() => AddFiles(listing.SelectedItems!.Cast<BrowserEntry>().Where(e => e.Regular).Select(e => e.Path)))),
                Action("Preview selected text…", async () =>
                {
                    if (listing.SelectedItem is not BrowserEntry { Regular: true } entry) throw new InvalidOperationException("Select a regular text file.");
                    var supported = new[] { ".txt", ".md", ".json", ".xml", ".csv", ".log", ".ini", ".yaml", ".yml", ".toml", ".cs", ".py", ".js" };
                    if (!supported.Contains(Path.GetExtension(entry.Path).ToLowerInvariant())) throw new IOException("This file extension is not supported for text preview.");
                    string text = await Task.Run(() =>
                    {
                        using var input = new FileStream(Paths.Regular(entry.Path), FileMode.Open, FileAccess.Read, FileShare.Read);
                        if (input.Length > 1024 * 1024) throw new IOException("Text preview is limited to 1 MiB.");
                        var bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes);
                        return new UTF8Encoding(false, true).GetString(bytes);
                    });
                    var dialog = new Window { Title = entry.Name + " — read-only preview", Width = 850, Height = 600,
                        Content = new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, Margin = new Avalonia.Thickness(16), TextWrapping = Avalonia.Media.TextWrapping.Wrap } };
                    await dialog.ShowDialog(this);
                }), Action("Close folder tab", () => Do(() => { tabs.Remove(tab); browserTabs.ItemsSource = tabs.ToArray(); }))));
            content.Children.Add(listing); content.Children.Add(coverage); tab.Content = new ScrollViewer { Content = content }; tabs.Add(tab); browserTabs.ItemsSource = tabs.ToArray(); browserTabs.SelectedItem = tab;
            // Loading is explicit: opening a tab does not start filesystem work outside the operation guard.
        }
        prefix.TextChanged += (_, _) => plan = []; destination.TextChanged += (_, _) => plan = [];
        body.Children.Add(Actions(Action("Choose folder tab…", async () => { string? path = await PickFolder(); if (path != null) NewFolder(path); }),
            Action("Bookmark current folder", () => Do(() =>
            {
                Paths.RefuseLinks(currentFolder); if (!Directory.Exists(currentFolder)) throw new DirectoryNotFoundException();
                if (bookmarks.Records.Any(b => b.Path == currentFolder)) return;
                if (bookmarks.Records.Count >= 200) throw new InvalidOperationException("At most 200 bookmarks.");
                bookmarks.Save(bookmarks.Records.Append(new(currentFolder))); ReloadBookmarks();
            })), bookmarkList,
            Action("Open bookmark", () => Do(() => { if (bookmarkList.SelectedItem is not string path) throw new InvalidOperationException("Select a bookmark."); NewFolder(path); })),
            Action("Remove bookmark", () => Do(() => { int index = bookmarkList.SelectedIndex; if (index < 0) throw new InvalidOperationException("Select a bookmark."); bookmarks.Save(bookmarks.Records.Where((_, i) => i != index)); ReloadBookmarks(); }))));
        body.Children.Add(browserTabs); body.Children.Add(Text("File operations — selected paths")); body.Children.Add(files);
        body.Children.Add(Actions(Action("Choose files…", async () => AddFiles(await PickFiles("Choose files for review", true))),
            Action("Clear selection", () => Do(() => { selectedFiles.Clear(); ReloadFiles(); })),
            Action("Remove selected paths", () => Do(() => { foreach (var path in files.SelectedItems!.Cast<string>().ToArray()) selectedFiles.Remove(path); ReloadFiles(); }))));
        body.Children.Add(prefix); body.Children.Add(destination);
        body.Children.Add(Actions(Action("Choose move destination…", async () => { var folder = await PickFolder(); if (folder != null) destination.Text = folder; }),
            Action("Preview rename/move", async () =>
            {
                if (!string.IsNullOrWhiteSpace(destination.Text))
                {
                    string target = Path.GetFullPath(destination.Text);
                    foreach (string root in new[] { profile, AppContext.BaseDirectory })
                    { string protectedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)); if (target == protectedRoot || target.StartsWith(protectedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new IOException("Choose a destination outside program/profile folders."); }
                }
                plan = await FileMoves.PreviewAsync(selectedFiles.ToArray(), string.IsNullOrEmpty(prefix.Text) ? null : prefix.Text, string.IsNullOrWhiteSpace(destination.Text) ? null : destination.Text, operation!.Token);
                review.Text = string.Join("\n\n", plan.Select(m => m.Source + "\n→ " + m.Destination)) + "\n\nApply is a separate action. Existing destinations are refused. Cross-filesystem moves copy and verify before deleting the source. Journals contain paths, not file backups.";
            }),
            Action("Apply reviewed plan…", async () =>
            {
                if (plan.Length == 0) throw new InvalidOperationException("Preview a new plan first.");
                var pending = plan; if (!await Confirm("Apply reviewed file operations?", review.Text ?? "")) return;
                plan = []; undo = []; var result = await FileMoves.ApplyAsync(pending, Path.Combine(profile, "Recovery"), operation!.Token);
                undo = FileMoves.UndoPlan(result.Completed); selectedFiles.Clear(); selectedFiles.AddRange(result.Completed.Select(m => m.Destination)); ReloadFiles();
                review.Text = "Completed " + result.Completed.Length + " move(s).\nJournal: " + result.Journal; status.Text = "Session undo is available. Keep independent file-content backups.";
            }),
            Action("Review session undo…", async () =>
            {
                if (undo.Length == 0) throw new InvalidOperationException("No completed operation is available for session undo.");
                if (!await Confirm("Undo the last completed operation?", string.Join("\n\n", undo.Select(m => m.Source + "\n→ " + m.Destination)))) return;
                var pending = undo; undo = []; var result = await FileMoves.ApplyAsync(pending, Path.Combine(profile, "Recovery"), operation!.Token);
                selectedFiles.Clear(); selectedFiles.AddRange(result.Completed.Select(m => m.Destination)); ReloadFiles(); status.Text = "Undo completed. Journal: " + result.Journal;
            }),
            Action("Compare duplicate contents", async () =>
            {
                string[] selected = files.SelectedItems!.Cast<string>().ToArray(); if (selected.Length == 0) selected = selectedFiles.ToArray();
                comparison = await FileComparison.CompareAsync(selected, operation!.Token);
                review.Text = $"Matching groups: {comparison.Groups.Length}; skipped paths: {comparison.SkippedPaths}; complete: {comparison.Complete}\n" + comparison.Coverage + "\n\n" +
                    string.Join("\n\n", comparison.Groups.Take(50).Select(g => string.Join("\n", g.Paths.Take(8)))) + "\nFull details are available in an explicit new-file JSON export.";
            }),
            Action("Save new comparison JSON…", async () =>
            {
                if (comparison == null) throw new InvalidOperationException("Complete a comparison first.");
                var output = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save a new comparison report", SuggestedFileName = "comparison.json", DefaultExtension = "json" });
                if (output == null) return; string path = output.TryGetLocalPath() ?? throw new IOException("Choose a local path.");
                await FileComparison.ExportNewAsync(path, comparison, [profile, AppContext.BaseDirectory], operation!.Token); status.Text = "New comparison report saved. It includes local file paths; review before sharing.";
            }),
            Action("Review recovery records", async () =>
            {
                string folder = Path.Combine(profile, "Recovery"); Paths.RefuseLinks(folder);
                if (!Directory.Exists(folder)) { review.Text = "No recovery journals yet."; return; }
                var records = await Task.Run(() => Directory.EnumerateFiles(folder, "*.jsonl").OrderByDescending(File.GetLastWriteTimeUtc).Take(10).Select(path =>
                {
                    Paths.Regular(path); if (new FileInfo(path).Length > 4 * 1024 * 1024) return path + " — open this large journal separately.";
                    return path + "\n" + File.ReadAllText(path);
                }).ToArray());
                review.Text = "Inspect both paths after interruption. Journals are not file-content backups; no recovery runs automatically.\n\n" + string.Join("\n\n", records);
            })));
        body.Children.Add(review); ReloadBookmarks(); NewFolder(currentFolder);
    }
}
