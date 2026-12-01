#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FishBowl.Corner.Core;
using Shoal.Shared.UI;
using Shoal.Utilities.Core;

namespace EmulatorHub;

public partial class MainWindow
{
    private CornerLauncher? characterCorner;
    private RecordFile<CharacterPreference>? characterPreference;
    private CharacterPreference characterCurrent = new("", true);
    private readonly List<Bitmap> characterFrames = new();
    private IReadOnlyList<CharacterFrame> characterDecoded = Array.Empty<CharacterFrame>();
    private readonly DispatcherTimer characterTimer = new();
    private int characterFrame;
    private string? characterWarning;
    private string CornerDirectory => Path.Combine(Store.DataDirectory, "Launcher");
    private string CharacterFolder => Path.Combine(CornerDirectory, "Characters");

    private void ConfigureCornerLauncher()
    {
        using var originalArtwork = typeof(MainWindow).Assembly.GetManifestResourceStream("FishBowl.png") ?? throw new IOException("Original FishBowl artwork is missing.");
        using var artwork = Characters.OriginalIcon(originalArtwork);
        characterCorner = new(this, "FishBowl", Path.Combine(CornerDirectory, "corner-v1.json"), artwork, 1, SetStatus);
        try
        {
            characterPreference = new(Path.Combine(CornerDirectory, "character-v1.json"), CharacterPreference.Valid, 1);
            characterCurrent = characterPreference.Records.SingleOrDefault() ?? new("", true);
            LoadCharacter();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { characterWarning = "Character settings were preserved: " + error.Message; }
        characterTimer.Tick += (_, _) =>
        {
            if (characterCorner.IsVisible && characterCurrent.Animate && characterFrames.Count > 1)
            {
                characterFrame = (characterFrame + 1) % characterFrames.Count;
                characterCorner.SetCharacterFrame(characterFrames[characterFrame]);
                characterTimer.Interval = TimeSpan.FromMilliseconds(characterDecoded[characterFrame].Milliseconds);
            }
        };
        KeyDown += async (_, key) =>
        {
            if (key.KeyModifiers != (KeyModifiers.Control | KeyModifiers.Shift)) return;
            if (key.Key == Key.M) { characterCorner.SetEnabled(!characterCorner.Enabled); key.Handled = true; }
            else if (key.Key == Key.K) { key.Handled = true; await ShowCornerSettings(); }
        };
        Closed += (_, _) => { characterTimer.Stop(); characterCorner.Dispose(); characterPreference?.Dispose(); foreach (var frame in characterFrames) frame.Dispose(); characterFrames.Clear(); };
    }
    private void LoadCharacter()
    {
        var prepared = PrepareCharacter(characterCurrent.Image);
        InstallCharacter(prepared.Decoded, prepared.Frames);
    }
    private (IReadOnlyList<CharacterFrame> Decoded, List<Bitmap> Frames) PrepareCharacter(string image)
    {
        if (image.Length == 0) return (Array.Empty<CharacterFrame>(), new List<Bitmap>());
        var decoded = Characters.Decode(Characters.Read(Path.Combine(CharacterFolder, image)));
        var frames = new List<Bitmap>();
        try { foreach (var frame in decoded) { using var stream = new MemoryStream(frame.Png, false); frames.Add(new Bitmap(stream)); } return (decoded, frames); }
        catch { foreach (var frame in frames) frame.Dispose(); throw; }
    }
    private void InstallCharacter(IReadOnlyList<CharacterFrame> decoded, List<Bitmap> frames)
    {
        characterTimer.Stop(); characterCorner?.SetCharacterFrame(null);
        foreach (var frame in characterFrames) frame.Dispose(); characterFrames.Clear(); characterFrame = 0;
        characterDecoded = decoded; characterFrames.AddRange(frames);
        if (characterFrames.Count == 0) return;
        characterCorner?.SetCharacterFrame(characterFrames[0]);
        characterTimer.Interval = TimeSpan.FromMilliseconds(characterDecoded[0].Milliseconds);
        characterTimer.Start();
    }
    private async Task ShowCornerSettings()
    {
        if (characterCorner == null) return;
        using var cancellation = new CancellationTokenSource();
        var dialog = new FishDialog("FishBowl corner launcher", 580);
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(18) };
        var enabled = characterCorner.Option(); panel.Children.Add(enabled);
        panel.Children.Add(Ui.Text("40 logical pixels. Click to restore this FishBowl window. Closing FishBowl closes its corner icon. Your desktop compositor controls placement and stacking.", 14));
        var animate = new CheckBox { Content = "Animate character GIFs", IsChecked = characterCurrent.Animate };
        panel.Children.Add(animate);
        var notice = Ui.Text(characterWarning ?? characterCorner.Warning ?? (characterCurrent.Image.Length == 0 ? "Appearance: original FishBowl icon" : "Appearance: custom character"), 14);
        panel.Children.Add(notice);
        string selected = characterCurrent.Image;
        bool closed = false, pending = false;
        var original = new Button { Content = "Use original FishBowl icon" };
        original.HotKey = new KeyGesture(Key.I, KeyModifiers.Control | KeyModifiers.Alt);
        var custom = new Button { Content = "Choose character PNG or GIF…" };
        var slime = new Button { Content = "Get Dragon Quest slime GIF" };
        var apply = new Button { Content = "Apply character appearance", IsEnabled = characterPreference != null };
        apply.HotKey = new KeyGesture(Key.Enter, KeyModifiers.Control);
        void Pending(bool value)
        {
            pending = value; original.IsEnabled = custom.IsEnabled = slime.IsEnabled = animate.IsEnabled = !value;
            enabled.IsEnabled = !value && characterCorner.Writable;
            apply.IsEnabled = !value && characterPreference != null;
        }
        original.Click += (_, _) => { if (!pending) { selected = ""; notice.Text = "Appearance: original FishBowl icon (apply to save)"; } };
        custom.Click += async (_, _) =>
        {
            if (pending) return; Pending(true);
            try
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a character PNG or GIF", AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType("Character PNG or GIF") { Patterns = new[] { "*.png", "*.gif" } } } });
                if (closed || files.Count == 0) return;
                string path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a local regular image file.");
                string imported = await Task.Run(() => Characters.Import(CharacterFolder, Characters.Read(path)), cancellation.Token);
                if (!closed) { selected = imported; notice.Text = "Appearance: custom character (apply to save)"; }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException or ArgumentException)
            { if (!closed) notice.Text = "Character was not selected: " + error.Message; }
            finally { if (!closed) Pending(false); }
        };
        slime.Click += async (_, _) =>
        {
            if (pending) return; Pending(true); notice.Text = "Downloading a slime GIF from Dragon Quest Wiki…";
            try
            {
                byte[] bytes = await Characters.DownloadSlime(cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                string imported = await Task.Run(() => Characters.Import(CharacterFolder, bytes), cancellation.Token);
                if (!closed) { selected = imported; notice.Text = "Appearance: Dragon Quest slime · Dragon Quest Wiki / Square Enix (apply to save)"; }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException or System.Net.Http.HttpRequestException)
            { if (!closed) notice.Text = "Slime download failed or was canceled. Existing appearance was kept. " + error.Message; }
            finally { if (!closed) Pending(false); }
        };
        apply.Click += (_, _) =>
        {
            if (pending || characterPreference == null) return;
            try
            {
                var next = characterCurrent with { Image = selected, Animate = animate.IsChecked == true };
                var prepared = PrepareCharacter(selected);
                bool adopted = false;
                try
                {
                    characterPreference.Save(new[] { next }); characterCurrent = next;
                    InstallCharacter(prepared.Decoded, prepared.Frames); adopted = true; notice.Text = "Character appearance saved.";
                }
                finally { if (!adopted) foreach (var frame in prepared.Frames) frame.Dispose(); }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            { notice.Text = "Appearance was not applied: " + error.Message; }
        };
        foreach (var control in new Control[] { original, custom, slime, apply }) panel.Children.Add(control);
        panel.Children.Add(Ui.Text("Slime attribution/source: " + Characters.SlimeSource + " · Square Enix character. Download is optional; no game artwork is bundled.", 12));
        var close = new Button { Content = "Close" }; close.Click += (_, _) => dialog.Close(); panel.Children.Add(close);
        dialog.Closed += (_, _) => { closed = true; cancellation.Cancel(); };
        dialog.Content = new ScrollViewer { Content = panel };
        await dialog.Present(this);
    }
}
