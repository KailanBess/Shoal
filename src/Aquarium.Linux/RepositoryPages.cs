using Aquarium.Linux.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace Aquarium.Linux;

public sealed partial class AquariumWindow
{
    private string repositoryQuery = "";
    private RepositorySearch? repositorySearch;
    private DateTimeOffset? repositoryObserved;
    private void RenderRepositories()
    {
        body.Children.Add(Label("Pacman system packages", 24));
        body.Children.Add(Label("Search your configured repository databases, review a package, then open the normal authenticated pacman transaction. Searches use cached metadata and do not refresh databases or install anything. Installation includes a full system upgrade; removal preserves normal dependency checks and configuration handling.", 14, true));
        var query = new TextBox { Text = repositoryQuery, Watermark = "Search repositories, for example: firefox", MaxLength = 64 };
        Avalonia.Automation.AutomationProperties.SetName(query, "Search pacman repositories");
        query.TextChanged += (_, _) => repositoryQuery = query.Text ?? "";
        var results = new ListBox { Height = 220, ItemsSource = repositorySearch?.Packages ?? [],
            ItemTemplate = new FuncDataTemplate<RepositoryPackage>((item, _) => Label(item == null ? "" : item.Target + " · " + item.Version + "\n" + item.Description, 13)) };
        body.Children.Add(query);
        body.Children.Add(Row(AsyncButton("Search repositories", async token =>
        { repositorySearch = await RepositoryPackages.Search(repositoryQuery, token); repositoryObserved = DateTimeOffset.UtcNow; Render(); }),
            AsyncButton("Review selected package…", async token =>
            { if (results.SelectedItem is not RepositoryPackage selected) throw new IOException("Select an observed repository package first."); await ReviewRepositoryPackage(selected, token); }),
            Button("Open pacman help in terminal", () => Launch("/usr/bin/konsole", "--hold", "-e", "/usr/bin/pacman", "--help"))));
        body.Children.Add(Label(repositorySearch?.Detail ?? "Repository packages have not been searched in this session.", 13, true));
        if (repositoryObserved != null) body.Children.Add(Label("Metadata observation: " + repositoryObserved.Value.ToLocalTime().ToString("g"), 12, true));
        body.Children.Add(results);
        body.Children.Add(Label("Aquarium family packages", 24));
    }
    private async Task ReviewRepositoryPackage(RepositoryPackage package, CancellationToken token)
    {
        var info = await RepositoryPackages.Info(package, token);
        if (info.State != Availability.Available) throw new IOException(info.Detail);
        var local = await RepositoryPackages.Installed(package, token);
        var dialog = new Window { Title = "Review pacman package", Width = 820, Height = 650, MinWidth = 560, MinHeight = 380, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var root = new DockPanel { Margin = new Thickness(20), LastChildFill = true };
        var footer = new StackPanel { Spacing = 10 }; var install = Button("Review installation…", () => dialog.Close(1)); var remove = Button("Review removal…", () => dialog.Close(2)); remove.IsEnabled = local.State == Availability.Installed;
        var close = Button("Close", () => dialog.Close(0)); footer.Children.Add(Label(local.Detail + (local.Version == null ? "" : " Installed version: " + local.Version), 13, true));
        footer.Children.Add(Label("The terminal rechecks the actual transaction and asks before changing packages. Shoal's installed-system helper creates a root/EFI checkpoint first. Home and personal content need separate backups.", 13, true));
        footer.Children.Add(Row(install, remove, close)); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = Label(package.Target + "\n\n" + info.Text), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }); dialog.Content = root;
        dialog.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => close.Focus());
        dialog.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { dialog.Close(0); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        using var cancellation = token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => dialog.Close(0)));
        int choice = await dialog.ShowDialog<int>(this); token.ThrowIfCancellationRequested();
        if (choice == 0) return;
        if (!File.Exists("/usr/bin/shoal-system")) throw new IOException("The installed-system package helper is unavailable. Repository review remains available.");
        bool installing = choice == 1; string target = installing ? package.Target : package.Name;
        if (!installing && (await RepositoryPackages.Installed(package, token)).State != Availability.Installed) throw new IOException("The package is no longer observed as installed. Review it again.");
        if (!await Confirm(installing ? "Review pacman installation" : "Review pacman removal", target + "\n\n" + (installing ? "The authenticated terminal prepares a checkpoint, then pacman reviews a full system upgrade and the selected package installation." : "The authenticated terminal prepares a checkpoint, then pacman reviews removing the selected package with normal dependency and configuration checks.") + " Review the actual affected packages before confirming in the terminal.")) return;
        Launch("/usr/bin/konsole", "--hold", "-e", "/usr/bin/sudo", "/usr/bin/shoal-system", installing ? "install" : "remove", "--package", target);
    }
}
