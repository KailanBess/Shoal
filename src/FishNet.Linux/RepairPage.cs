using Avalonia.Controls;
using FishNet.Linux.Core;

namespace FishNet.Linux;

public sealed partial class FishNetWindow
{
    private async Task Message(string caption, string message)
    {
        var dialog = new Window { Title = caption, Width = 720, Height = 440, MinWidth = 440, MinHeight = 280, WindowStartupLocation = WindowStartupLocation.CenterOwner }; DialogKeys(dialog);
        var root = new DockPanel { Margin = new Avalonia.Thickness(20), LastChildFill = true }; var close = new Button { Content = "Close" }; close.Click += (_, _) => dialog.Close(); DockPanel.SetDock(close, Dock.Bottom); root.Children.Add(close); root.Children.Add(new ScrollViewer { Content = Text(message) }); dialog.Content = root;
        using var cancellation = operation!.Token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => dialog.Close())); await dialog.ShowDialog(this);
    }
    private void RepairControls()
    {
        var previous = Input("Previous absolute media folder"); var replacement = Input("Replacement absolute media folder"); replacement.IsReadOnly = true;
        body.Children.Add(Text("Repair moved media folder", 20)); body.Children.Add(previous); body.Children.Add(replacement);
        body.Children.Add(Text("Preview missing references that exist at the same relative paths. Only known catalog/playlist/queue/watch/download references change; media files are never moved. Original record backups are retained. FishNet closes after a completed repair so all records reopen together."));
        body.Children.Add(Actions(Action("Choose replacement folder…", async () => { var folder = await Folder(); if (folder != null) replacement.Text = folder; }),
            Action("Preview and repair references…", async () =>
            {
                string oldRoot = previous.Text ?? "", newRoot = replacement.Text ?? "";
                var plan = await Task.Run(() => ProfileRepair.Prepare(profile, oldRoot, newRoot), operation!.Token);
                if (plan.After.Count == 0) { notice.Text = "No eligible missing references with available replacements were observed."; return; }
                if (!await Confirm("Apply this record repair?", string.Join("\n\n", plan.Changes.Select(c => c.Previous + "\n→ " + c.Replacement)) + $"\n\nChanges affect {plan.After.Count} record files. Original records are backed up; media files are kept. FishNet will close after publication.")) return;
                recordRepairRunning = skipSaveOnClose = true;
                try
                {
                    string backup = await Task.Run(() => ProfileRepair.Apply(profile, plan), operation.Token); closeAfterOperation = true;
                    await Message("Record repair completed", "Original record backups: " + backup + "\nMedia files were not moved. Reopen FishNet after closing this message to load the repaired records.");
                }
                catch (Exception e)
                {
                    if (ProfileRepair.Pending(profile)) { closeAfterOperation = true; await Message("Record repair needs review", e.Message + "\nReopen FishNet to review the retained original backups. Affected record edits remain unavailable until recovery."); }
                    throw;
                }
                finally { if (!closeAfterOperation) recordRepairRunning = skipSaveOnClose = false; }
            }),
            Action("Review interrupted record repair…", async () =>
            {
                string review = ProfileRepair.ReviewPending(profile);
                if (!ProfileRepair.Pending(profile)) { await Message("Record repair recovery", review); return; }
                if (!await Confirm("Restore original app records?", review + "\nOnly matching known before/after states may be restored. Intervening edits and unrecognized markers are refused. FishNet closes after recovery.")) return;
                recordRepairRunning = skipSaveOnClose = true;
                try
                {
                    await Task.Run(() => ProfileRepair.Recover(profile), operation!.Token); closeAfterOperation = true;
                    await Message("Original records restored", "Media files were not changed. Reopen FishNet after this message closes.");
                }
                finally { if (!closeAfterOperation) recordRepairRunning = skipSaveOnClose = false; }
            })));
    }
}
