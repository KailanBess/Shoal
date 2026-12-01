using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Shoal.Utilities.Core;

namespace Shoal.Shared.UI;

public sealed record CornerPreference([property: JsonRequired] bool Enabled)
{ [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; } }

// Owns no app process and requires no Aquarium hub. The caller supplies an
// authenticated restore callback when its existing app-lock policy requires one.
public sealed class CornerLauncher : IDisposable
{
    private readonly Window owner;
    private readonly string appName;
    private readonly int slot;
    private readonly Func<Task>? restore;
    private readonly Action<string> report;
    private readonly RecordFile<CornerPreference>? preferences;
    private CornerPreference current = new(false);
    private readonly Window popup;
    private readonly Image icon;
    private readonly Bitmap? bitmap;
    private readonly Avalonia.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<WeakReference<CheckBox>> options = [];
    private WindowState previousState = WindowState.Normal;
    private bool disposed, restoring, dismissed;
    public bool Enabled => current.Enabled;
    public bool Writable => preferences != null && bitmap != null;
    public string? Warning { get; }
    public bool IsVisible => !disposed && popup.IsVisible;
    // Caller owns bounded decoded frames and updates only on the UI thread.
    // Null restores the original app artwork; owner/authentication semantics stay
    // entirely in the existing restore callback above.
    public void SetCharacterFrame(IImage? frame) { if (!disposed) icon.Source = frame ?? bitmap; }

    public CornerLauncher(Window owner, string appName, string preferenceFile, Stream artwork, int slot, Action<string> report, Func<Task>? restore = null)
    {
        this.owner = owner; this.appName = appName; this.slot = slot; this.report = report; this.restore = restore;
        try { using var png = IconArtwork.Png(artwork); bitmap = new Bitmap(png); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException or InvalidOperationException)
        { Warning = "Corner artwork could not be decoded; the launcher stays unavailable. " + e.Message; }
        icon = new Image { Source = bitmap, Width = 30, Height = 30, Stretch = Stretch.Uniform };
        try
        { preferences = new(preferenceFile, _ => true, 1); current = preferences.Records.SingleOrDefault() ?? new(false); }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        { Warning = (Warning == null ? "" : Warning + "\n") + "Corner preference could not be opened; existing bytes were preserved. " + e.Message; }
        var button = new Button { Content = icon, Padding = new Thickness(4), HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(button, "Open " + appName); ToolTip.SetTip(button, "Open " + appName);
        popup = new Window
        {
            Title = appName + " corner", Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, MaxWidth = 40, MaxHeight = 40,
            CanResize = false, SystemDecorations = SystemDecorations.None, ShowInTaskbar = false, Topmost = true,
            Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Content = new Border { CornerRadius = new CornerRadius(20), ClipToBounds = true, Background = Brush.Parse("#102630"), Child = button }
        };
        button.Click += async (_, _) =>
        {
            Trace("click owner=" + owner.WindowState + " previous=" + previousState);
            if (restoring || disposed) return; restoring = true;
            try
            {
                if (restore != null) await restore();
                else { owner.WindowState = previousState; owner.Show(); owner.Activate(); }
                Trace("restore returned owner=" + owner.WindowState + " visible=" + owner.IsVisible);
                if (owner.WindowState != WindowState.Minimized) popup.Hide();
            }
            catch (Exception e) { report("Could not restore " + appName + ": " + e.Message); }
            finally { restoring = false; }
        };
        popup.Closing += (_, e) => { if (!disposed) { e.Cancel = true; dismissed = true; popup.Hide(); } };
        popup.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent,
            (_, e) => Trace("pointer pressed=" + e.GetPosition(popup) + " enabled=" + button.IsEnabled), Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        popup.AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent,
            (_, e) => Trace("pointer released=" + e.GetPosition(popup) + " over=" + button.IsPointerOver), Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        owner.PropertyChanged += Changed; owner.Closed += Closed;
        timer.Tick += (_, _) => { if (!disposed && popup.IsVisible) Position(); }; timer.Start();
        Update();
    }
    public CheckBox Option()
    {
        var box = new CheckBox { Content = "Show app icon in the corner when minimized", IsChecked = current.Enabled, IsEnabled = Writable };
        ToolTip.SetTip(box, Warning ?? "40 logical pixels. Ctrl+Shift+M toggles this option. The desktop compositor may control exact placement or stacking.");
        box.PropertyChanged += (_, e) => { if (e.Property == ToggleButton.IsCheckedProperty) SetEnabled(box.IsChecked == true); };
        options.Add(new(box)); return box;
    }
    public void SetEnabled(bool enabled)
    {
        if (disposed || current.Enabled == enabled) return;
        try
        {
            if (preferences == null || enabled && bitmap == null) throw new IOException(Warning);
            var next = current with { Enabled = enabled }; preferences.Save([next]); current = next; dismissed = false; Update();
        }
        catch (Exception e) { report("Corner option was not saved: " + e.Message); }
        foreach (var reference in options.ToArray())
        { if (reference.TryGetTarget(out var option)) { if (option.IsChecked != current.Enabled) option.IsChecked = current.Enabled; } else options.Remove(reference); }
    }
    private void Changed(object? sender, AvaloniaPropertyChangedEventArgs e)
    { if (e.Property == Window.WindowStateProperty) { Trace("owner state=" + owner.WindowState); Update(); } }
    private void Trace(string value)
    { if (Environment.GetEnvironmentVariable("SHOAL_CORNER_DIAGNOSTICS") == "1") Console.Error.WriteLine(appName + " corner: " + value); }
    private void Update()
    {
        if (disposed) return;
        if (owner.WindowState != WindowState.Minimized)
        { previousState = owner.WindowState; dismissed = false; popup.Hide(); return; }
        if (current.Enabled && bitmap != null && !dismissed) { popup.Show(); Position(); } else popup.Hide();
    }
    private void Position()
    {
        var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
        if (screen == null) return; var area = screen.WorkingArea; int size = (int)Math.Ceiling(40 * popup.RenderScaling), gap = (int)Math.Ceiling(8 * popup.RenderScaling);
        popup.Position = new PixelPoint(Math.Max(area.X, area.Right - gap - (slot + 1) * (size + gap)), Math.Max(area.Y, area.Bottom - gap - size));
    }
    private void Closed(object? sender, EventArgs e) => Dispose();
    public void Dispose()
    {
        if (disposed) return; disposed = true; timer.Stop(); owner.PropertyChanged -= Changed; owner.Closed -= Closed;
        popup.Close(); icon.Source = null; bitmap?.Dispose(); preferences?.Dispose(); options.Clear();
    }
}
