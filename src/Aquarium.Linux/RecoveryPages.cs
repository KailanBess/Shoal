using Aquarium.Linux.Core;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Shoal.Utilities.Core;

namespace Aquarium.Linux;

public sealed partial class AquariumWindow
{
    private void RenderRecovery()
    {
        body.Children.Add(Label("Create an encrypted copy of known Linux app JSON records. Close companion apps first for a coherent set. Records are authenticated individually and by an encrypted manifest. Each record is limited to 8 MiB, the suite to 64 MiB. Games, saves, media, programs, security secrets and external recovery files are excluded."));
        body.Children.Add(Label("Restore publishes a fresh directory after every selected record has authenticated. It never overwrites an active profile. Open a recovered copy below to use it in an independent app instance; the original profile stays available. Unsupported Windows layouts are not translated. Temporary plaintext records are stored privately during restore and removed afterward; secure disk erasure is not claimed.", 14, true));
        body.Children.Add(Label("Managed profiles: " + string.Join(", ", SuiteRecords.Files.Keys), 13, true));
        body.Children.Add(AsyncButton("Create encrypted suite copy…", async token =>
        {
            string? destination = await ChooseNewDirectory("Choose a folder for the new encrypted suite copy", "aquarium-backup"); if (destination == null) return;
            string? password = await Password("Create encrypted suite copy", true); if (password == null) return;
            try
            {
                string root = Path.GetDirectoryName(profile)!;
                var result = await Task.Run(() => SuiteRecords.Capture(root, destination, password, token), token);
                Log("backup-created"); Say($"Encrypted suite copy created: {result.Records.Length} records.\n{destination}");
            }
            finally { password = null; }
        }));
        body.Children.Add(AsyncButton("Restore into a new directory…", async token =>
        {
            var selected = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose the encrypted suite backup folder", SuggestedStartLocation = await PickerHome() });
            if (selected.Count == 0) return; string source = selected[0].TryGetLocalPath() ?? throw new System.IO.IOException("Choose a local folder.");
            Paths.Regular(Path.Combine(source, "manifest.aqr"));
            string? destination = await ChooseNewDirectory("Choose a parent for recovered records", "aquarium-recovered"); if (destination == null) return;
            string? password = await Password("Authenticate suite recovery", false); if (password == null) return;
            try
            {
                var result = await Task.Run(() => SuiteRecords.Restore(source, destination, password, token), token);
                Log("backup-restored"); Say($"Authenticated and restored {result.Records.Length} records to a fresh directory. Active profiles were preserved.\n{destination}");
                try { recoveryProfiles?.Save(recoveryProfiles.Records.Append(new(Path.GetFileName(destination), destination)).TakeLast(50)); }
                catch (Exception e) { Say("Records were recovered successfully, but the profile shortcut could not be saved.\n" + destination + "\n" + e.Message); }
                Render();
            }
            finally { password = null; }
        }));
        body.Children.Add(Button("Cancel current operation", () => operation?.Cancel()));
        body.Children.Add(Label("Recovered profile copies", 22));
        body.Children.Add(Label("These launch routes set a separate data root for that process and its children. They do not replace the desktop's default profile. Original media/save paths remain references and may need relinking on another machine.", 13, true));
        foreach (var recovered in recoveryProfiles?.Records ?? [])
        {
            var panel = new StackPanel { Spacing = 10 }; panel.Children.Add(Label(recovered.Name, 20)); panel.Children.Add(Label(recovered.Root, 13, true));
            foreach (var app in Suite.Apps)
            {
                string folder = SuiteRecords.ProfileFolder(app.Package);
                if (Directory.Exists(Path.Combine(recovered.Root, folder))) panel.Children.Add(Button("Open recovered " + app.Name, () => RunSync(() => OpenRecovered(app, recovered.Root))));
            }
            panel.Children.Add(Button("Forget shortcut", () => RunSync(() => { recoveryProfiles!.Save(recoveryProfiles.Records.Where(p => p.Root != recovered.Root)); Render(); Say("Shortcut removed. Recovered files were kept."); })));
            body.Children.Add(Card(panel));
        }
    }
    private void OpenRecovered(SuiteApp app, string root)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Recovered app launch requires Linux.");
        if (!File.Exists(app.Executable)) throw new IOException("Install this native suite app before opening its recovered profile.");
        var start = SuiteRecords.ReviewLaunch(app.Package, root);
        using var process = System.Diagnostics.Process.Start(start);
        Say(process == null ? "The recovered instance could not be started." : "Opened an independent recovered instance; the default profile was preserved.");
    }
    private async Task<string?> ChooseNewDirectory(string title, string prefix)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = await PickerHome() }); if (folders.Count == 0) return null;
        string parent = folders[0].TryGetLocalPath() ?? throw new System.IO.IOException("Choose a local folder.");
        string destination = Path.Combine(parent, prefix + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        return await Confirm("Review new directory", destination + "\nA new directory will be created only after the operation finishes. Existing profiles will remain in place.") ? destination : null;
    }
    private async Task<string?> Password(string title, bool creating)
    {
        var dialog = new Window { Title = title, Width = 560, Height = 340, MinWidth = 420, MinHeight = 280, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Spacing = 12, Margin = new Avalonia.Thickness(20) };
        panel.Children.Add(Label(creating ? "Use a recovery passphrase of 12–1,024 characters. Keep it separately; the app cannot recover a forgotten passphrase." : "Enter this backup's passphrase. It is used only for this recovery operation."));
        var input = new TextBox { PasswordChar = '●', MaxLength = 1024, Watermark = "Recovery passphrase" }; var repeated = new TextBox { PasswordChar = '●', MaxLength = 1024, Watermark = "Repeat passphrase" };
        Avalonia.Automation.AutomationProperties.SetName(input, "Recovery passphrase"); Avalonia.Automation.AutomationProperties.SetName(repeated, "Repeat recovery passphrase"); panel.Children.Add(input); if (creating) panel.Children.Add(repeated);
        var error = Label(""); panel.Children.Add(error);
        panel.Children.Add(Row(Button("Continue", () =>
        { if (input.Text is not { Length: >= 1 } || creating && (input.Text.Length < 12 || input.Text != repeated.Text)) { error.Text = "Enter a valid passphrase" + (creating ? " and matching confirmation." : "."); return; } dialog.Close(true); }), Button("Cancel", () => dialog.Close(false))));
        dialog.Content = panel;
        dialog.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => input.Focus());
        dialog.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { dialog.Close(false); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        PropertyChanged += ClearWhenMinimized;
        void ClearWhenMinimized(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e) { if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized) { input.Text = repeated.Text = ""; dialog.Close(false); } }
        try { return await dialog.ShowDialog<bool>(this) ? input.Text : null; }
        finally { input.Text = repeated.Text = ""; PropertyChanged -= ClearWhenMinimized; }
    }
}
