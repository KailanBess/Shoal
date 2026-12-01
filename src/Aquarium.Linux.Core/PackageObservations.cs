using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Aquarium.Linux.Core;

public enum Availability { Installed, NotInstalled, Available, Unavailable, Unknown, Unsupported }
public sealed record PackageObservation(Availability State, string Detail, string? Version = null);
public sealed record UpdateObservation(Availability State, IReadOnlyList<string> Packages, string Detail);
public sealed record SuiteApp(string Name, string Package, string Executable, string Description);

public static class Suite
{
    public static readonly IReadOnlyList<SuiteApp> Apps = Array.AsReadOnly(new[]
    {
        new SuiteApp("Aquarium", "aquarium-shoal", "/usr/bin/aquarium", "Your Aquarium apps and system package review."),
        new SuiteApp("FishBowl", "fishbowl-shoal", "/usr/bin/fishbowl", "Your game library and Living Room interface."),
        new SuiteApp("FishNet", "fishnet-shoal", "/usr/bin/fishnet", "Music, video, photo and document libraries with native playback."),
        new SuiteApp("FishTank", "fishtank-shoal", "/usr/bin/fishtank", "Observed Linux health, explicit scans and authenticated record recovery."),
        new SuiteApp("File Organizer", "fileorganizer-shoal", "/usr/bin/aquarium-file-organizer", "Browse folders, compare contents and review moves."),
        new SuiteApp("Device Inventory", "deviceinventory-shoal", "/usr/bin/aquarium-device-inventory", "Devices, receipts, warranties and maintenance reminders."),
        new SuiteApp("Workspace Launcher", "workspacelauncher-shoal", "/usr/bin/aquarium-workspace-launcher", "Save application groups and review exact launches.")
    });
}

public static partial class PackageObservations
{
    [GeneratedRegex("^[a-z0-9][a-z0-9@+_.-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageName();
    [GeneratedRegex("^[A-Za-z0-9+_.:~\\-]{1,96}$", RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    public static PackageObservation ParsePackage(string package, int exitCode, string output, string error)
    {
        if (!PackageName().IsMatch(package)) throw new ArgumentException("Invalid fixed package identifier.");
        if (output.Length > 4096 || error.Length > 4096) return new(Availability.Unknown, "Package response exceeded its limit.");
        if (exitCode == 1 && output.Length == 0 && error.TrimEnd('\r', '\n') == $"error: package '{package}' was not found")
            return new(Availability.NotInstalled, "Not installed by pacman.");
        if (exitCode != 0) return new(Availability.Unavailable, "The package database could not be queried.");
        var fields = output.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (error.Length != 0 || fields.Length != 2 || fields[0] != package || !Version().IsMatch(fields[1]))
            return new(Availability.Unknown, "The package response was not recognized.");
        return new(Availability.Installed, "Installed via pacman.", fields[1]);
    }

    public static UpdateObservation ParseUpdates(int exitCode, string output, string error)
    {
        if (output.Length > 131072 || error.Length > 4096) return new(Availability.Unknown, [], "Update response exceeded its limit.");
        if (exitCode == 2 && string.IsNullOrWhiteSpace(output) && string.IsNullOrWhiteSpace(error))
            return new(Availability.Available, [], "No package updates were reported at this check.");
        if (exitCode != 0 || !string.IsNullOrWhiteSpace(error)) return new(Availability.Unavailable, [], "Updates could not be checked. Try again from the terminal.");
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length is 0 or > 1000) return new(Availability.Unknown, [], "The update response was not recognized.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4 || !PackageName().IsMatch(parts[0]) || !names.Add(parts[0]) || !Version().IsMatch(parts[1]) || parts[2] != "->" || !Version().IsMatch(parts[3]))
                return new(Availability.Unknown, [], "The update response was not recognized.");
        }
        return new(Availability.Available, Array.AsReadOnly(lines), "Package updates reported at this check; the terminal will review the current transaction again.");
    }

    public static async Task<PackageObservation> QueryAsync(string package, CancellationToken cancellation)
    {
        if (!Suite.Apps.Any(app => app.Package == package)) throw new ArgumentException("Package is outside the fixed suite catalog.");
        if (!OperatingSystem.IsLinux()) return new(Availability.Unsupported, "Package observations require Linux.");
        try
        {
            var response = await RunAsync("/usr/bin/pacman", ["--color", "never", "--config", "/etc/aquarium/pacman-query.conf", "-Q", "--", package], 4096, TimeSpan.FromSeconds(5), cancellation);
            return ParsePackage(package, response.Code, response.Output, response.Error);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception or OperationCanceledException)
        { return new(Availability.Unavailable, "The package database is unavailable or the query timed out."); }
    }

    public static async Task<UpdateObservation> CheckUpdatesAsync(CancellationToken cancellation)
    {
        if (!OperatingSystem.IsLinux()) return new(Availability.Unsupported, [], "Update checks require Linux.");
        try
        {
            var response = await RunAsync("/usr/bin/checkupdates", ["--nocolor"], 131072, TimeSpan.FromSeconds(90), cancellation);
            return ParseUpdates(response.Code, response.Output, response.Error);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception or OperationCanceledException)
        { return new(Availability.Unavailable, [], "Updates are unavailable, the tool is missing, or the check timed out."); }
    }

    internal static async Task<(int Code, string Output, string Error)> RunAsync(string program, string[] arguments, int limit, TimeSpan timeout, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(timeout);
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        start.Environment["LC_ALL"] = "C";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Command could not start.");
        try
        {
            var output = ReadBoundedAsync(process.StandardOutput, limit, deadline);
            var error = ReadBoundedAsync(process.StandardError, 4096, deadline);
            await Task.WhenAll(output, error, process.WaitForExitAsync(deadline.Token));
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader stream, int limit, CancellationTokenSource deadline)
    {
        var result = new StringBuilder();
        var buffer = new char[1024];
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), deadline.Token)) != 0)
        {
            if (result.Length + count > limit) { deadline.Cancel(); throw new InvalidDataException("Command response is too large."); }
            result.Append(buffer, 0, count);
        }
        return result.ToString();
    }
}
