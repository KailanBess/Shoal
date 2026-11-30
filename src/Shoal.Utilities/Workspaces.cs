using Avalonia.Controls;
using Shoal.Utilities.Core;
using System.Diagnostics;

namespace Shoal.Utilities;

public sealed partial class UtilityWindow
{
    private void Workspaces()
    {
        var data = Store<WorkspaceRecord>("workspaces-v1.json", WorkspaceRecord.Valid, 200);
        var saved = new ListBox { Height = 140 }; var apps = new ListBox { Height = 140 }; var draft = new List<WorkspaceApp>();
        var name = Input("Workspace name", 100); var executable = Input("Executable path — use Choose executable"); executable.IsReadOnly = true;
        var arguments = Input("Arguments: one exact argument per line"); arguments.AcceptsReturn = true; arguments.Height = 90;
        void Reload(int index = -1) { saved.ItemsSource = data.Records.Select(w => w.Name).ToArray(); saved.SelectedIndex = index; }
        void RefreshApps() => apps.ItemsSource = draft.Select(a => a.Executable + " · " + a.Arguments.Length + " argument(s)").ToArray();
        void Read() { var selected = saved.SelectedIndex >= 0 ? data.Records[saved.SelectedIndex] : null; name.Text = selected?.Name ?? ""; draft = selected?.Apps.ToList() ?? []; RefreshApps(); }
        saved.SelectionChanged += (_, _) => Read();
        body.Children.Add(Text("Wayland controls window placement. Workspaces launch reviewed executables; arbitrary position/size restoration is unavailable."));
        foreach (var c in new Control[] { saved, name, apps, executable, arguments }) body.Children.Add(c);
        body.Children.Add(Actions(
            Action("New workspace", () => Do(() => { saved.SelectedIndex = -1; Read(); })),
            Action("Choose executable…", async () => { var files = await PickFiles("Choose a trusted Linux executable"); if (files.Length > 0) executable.Text = Paths.Regular(files[0]); }),
            Action("Add application", () => Do(() =>
            {
                if (draft.Count >= 100) throw new InvalidOperationException("At most 100 apps per workspace.");
                var app = new WorkspaceApp(executable.Text ?? "", string.IsNullOrEmpty(arguments.Text) ? [] : arguments.Text.Replace("\r\n", "\n").Split('\n'));
                _ = app.ReviewLaunch(); draft.Add(app); RefreshApps(); executable.Text = arguments.Text = "";
            })),
            Action("Remove selected application", () => Do(() => { if (apps.SelectedIndex < 0) throw new InvalidOperationException("Select an application."); draft.RemoveAt(apps.SelectedIndex); RefreshApps(); })),
            Action("Save workspace", () => Do(() =>
            {
                int index = saved.SelectedIndex;
                var record = new WorkspaceRecord(name.Text?.Trim() ?? "", draft.ToArray()) { Extra = index >= 0 ? data.Records[index].Extra : null };
                if (data.Records.Where((_, i) => i != index).Any(w => w.Name.Equals(record.Name, StringComparison.Ordinal))) throw new InvalidOperationException("Choose a unique workspace name.");
                var next = data.Records.ToList(); if (index < 0) { if (next.Count >= 200) throw new InvalidOperationException("At most 200 workspaces."); index = next.Count; next.Add(record); } else next[index] = record;
                data.Save(next); Reload(index); status.Text = "Workspace saved.";
            })),
            Action("Review and open workspace…", async () =>
            {
                if (saved.SelectedIndex < 0) throw new InvalidOperationException("Select a saved workspace.");
                var selected = data.Records[saved.SelectedIndex];
                foreach (var app in selected.Apps) _ = app.ReviewLaunch();
                string review = string.Join("\n\n", selected.Apps.Select(a => a.Executable + "\n" + string.Join("\n", a.Arguments.Select(x => "  Argument: " + x))));
                if (!await Confirm("Open " + selected.Name + "?", review)) return;
                var results = new List<string>();
                foreach (var app in selected.Apps)
                {
                    operation!.Token.ThrowIfCancellationRequested();
                    try { using var process = Process.Start(app.ReviewLaunch()); results.Add(app.Executable + (process == null ? ": launch unavailable" : ": process started")); }
                    catch (Exception e) { results.Add(app.Executable + ": " + e.Message); }
                }
                status.Text = string.Join("\n", results) + "\nProcess start does not establish successful application startup.";
            }),
            Action("Delete workspace…", async () =>
            {
                int index = saved.SelectedIndex; if (index < 0) throw new InvalidOperationException("Select a workspace.");
                if (!await Confirm("Remove workspace?", data.Records[index].Name + "\nApplications and files will be kept.")) return;
                data.Save(data.Records.Where((_, i) => i != index)); Reload(); Read(); status.Text = "Workspace record removed.";
            })));
        Reload();
    }
}
