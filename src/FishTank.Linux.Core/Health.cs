using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FishTank.Linux.Core;

public sealed record Evidence(string Name, string State, string Detail);
public sealed record HealthSnapshot(DateTimeOffset ObservedUtc, IReadOnlyList<Evidence> Checks);
public sealed record CommandResult(int Code, string Output, string Error);

public static class BoundedCommand
{
    public static async Task<CommandResult> Run(string executable, string[] arguments, TimeSpan timeout, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(timeout);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.Environment["LC_ALL"] = "C";
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("The requested tool could not start.");
        async Task<string> Read(StreamReader reader, int maximum)
        {
            var text = new StringBuilder(); var buffer = new char[1024]; int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory(), deadline.Token)) != 0)
            {
                if (text.Length + count > maximum) { deadline.Cancel(); throw new InvalidDataException("Tool output exceeded its limit."); }
                text.Append(buffer, 0, count);
            }
            return text.ToString();
        }
        try
        {
            var output = Read(process.StandardOutput, 16384); var error = Read(process.StandardError, 4096);
            await Task.WhenAll(output, error, process.WaitForExitAsync(deadline.Token));
            return new(process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
        }
    }
}

public static partial class LinuxHealth
{
    private static string Read(string path) => Encoding.UTF8.GetString(LocalFiles.Read(path, 131072).Bytes);
    public static Evidence Memory(string input)
    {
        var total = Regex.Match(input, @"(?m)^MemTotal:\s+(\d+) kB$");
        var available = Regex.Match(input, @"(?m)^MemAvailable:\s+(\d+) kB$");
        if (!long.TryParse(total.Groups[1].Value, out long all) || !long.TryParse(available.Groups[1].Value, out long free) || all <= 0 || free < 0 || free > all)
            return new("Memory", "Unknown", "Memory observations were unavailable or malformed.");
        return new("Memory", "Observed", $"{free / 1024:N0} MiB available of {all / 1024:N0} MiB at this check.");
    }
    public static Evidence Service(string name, CommandResult result)
    {
        string value = result.Output.Trim();
        if (result.Error.Length != 0 || !new[] { "active", "inactive", "failed", "activating", "deactivating" }.Contains(value) || result.Code is not (0 or 3))
            return new(name, "Unknown", "Service evidence was unavailable; no protection state is inferred.");
        return new(name, value, "Observed unit state. Other services, firewall rules and remote reachability are not inferred.");
    }
    public static async Task<HealthSnapshot> Collect(CancellationToken cancellation)
    {
        var checks = new List<Evidence>();
        if (!OperatingSystem.IsLinux()) return new(DateTimeOffset.UtcNow, [new("Platform", "Unsupported", "Native system observations require Linux.")]);
        try { checks.Add(Memory(Read("/proc/meminfo"))); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { checks.Add(new("Memory", "Unknown", "Could not read memory evidence.")); }
        checks.Add(new("Application permissions", LocalFiles.geteuid() == 0 ? "Root" : "Unprivileged", "FishTank does not change system security settings or run its GUI as root."));
        try
        {
            var disk = new DriveInfo("/");
            checks.Add(new("System storage", "Observed", $"{disk.AvailableFreeSpace / (1024L * 1024 * 1024)} GiB free of {disk.TotalSize / (1024L * 1024 * 1024)} GiB."));
        }
        catch (IOException) { checks.Add(new("System storage", "Unknown", "Storage evidence was unavailable.")); }
        foreach (var unit in new[] { ("Firewall service", "firewalld.service"), ("SSH service", "sshd.service"), ("SSH socket", "sshd.socket") })
        {
            try { checks.Add(Service(unit.Item1, await BoundedCommand.Run("/usr/bin/systemctl", ["is-active", unit.Item2], TimeSpan.FromSeconds(5), cancellation))); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
            { checks.Add(new(unit.Item1, "Unknown", "The service could not be queried.")); }
        }
        try
        {
            var result = await BoundedCommand.Run("/usr/bin/shoal-system", ["status"], TimeSpan.FromSeconds(10), cancellation);
            using var data = JsonDocument.Parse(result.Output);
            if (result.Code != 0 || result.Error.Length != 0 || data.RootElement.GetProperty("schemaVersion").GetInt32() != 1) throw new InvalidDataException();
            bool live = data.RootElement.GetProperty("liveSession").GetBoolean();
            bool locked = data.RootElement.GetProperty("packageDatabaseLocked").GetBoolean();
            checks.Add(new("System package operation", locked ? "Locked" : "Observed unlocked", "A lock observation is not an update-availability or transaction-completion check."));
            checks.Add(new("System checkpoint context", live ? "Live session" : "Installed context", live ? "Installed checkpoints are unavailable in the live session." : "Review Btrfs/EFI coverage in the system helper before an administrator upgrade. User saves need separate backups."));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        { checks.Add(new("System checkpoint context", "Unknown", "The system helper is unavailable or its response was not recognized.")); }
        return new(DateTimeOffset.UtcNow, checks);
    }
    public static byte[] RedactedReport(HealthSnapshot snapshot) => JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, application = "FishTank Linux", observedUtc = snapshot.ObservedUtc, evidence = snapshot.Checks, scope = "Read-only observations; no usernames, selected file paths, credentials or hardware identifiers are collected." }, new JsonSerializerOptions { WriteIndented = true });
}

public sealed record ScanObservation(string State, string Detail);
public static class FileScanner
{
    public static ScanObservation Parse(CommandResult result) =>
        result.Output.Contains("Heuristics.Limits.Exceeded", StringComparison.Ordinal) || result.Error.Contains("Heuristics.Limits.Exceeded", StringComparison.Ordinal)
        ? new("Unknown", "The scanner reached an archive, file, recursion or time limit. The selected content was not fully scanned. No file was removed or quarantined.")
        : result.Code switch
    {
        0 when string.IsNullOrWhiteSpace(result.Error) => new("No detections reported", "The selected bytes produced no signature detection. This is not a guarantee of safety or current definitions."),
        1 => new("Detection reported", "The signature engine reported a detection. No file was removed or quarantined."),
        _ => new("Unknown", "The scanner could not complete; definitions, engine availability or permissions may be unavailable.")
    };
    public static async Task<ScanObservation> Scan(string source, CancellationToken cancellation, string? fixtureDatabase = null)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/clamscan")) return new("Unknown", "Install the ClamAV engine through the system package manager and maintain its readable signature database before scanning.");
        byte[] bytes = LocalFiles.Read(source, 32 * 1024 * 1024).Bytes;
        string directory = Path.Combine(Path.GetTempPath(), "fishtank-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string copy = Path.Combine(directory, "selected-bytes");
        try
        {
            var archiveLimit = ArchiveLimits.Review(bytes);
            if (archiveLimit != null) return archiveLimit;
            LocalFiles.PublishNew(copy, bytes);
            var arguments = new List<string> { "--stdout", "--no-summary", "--infected",
                "--max-filesize=32M", "--max-scansize=64M", "--max-files=1000", "--max-recursion=16",
                "--max-scantime=60000", "--alert-exceeds-max=yes" };
            if (fixtureDatabase != null) { Shoal.Utilities.Core.Paths.Regular(fixtureDatabase); arguments.Add("--database=" + fixtureDatabase); }
            arguments.Add("--"); arguments.Add(copy);
            return Parse(await BoundedCommand.Run("/usr/bin/clamscan", arguments.ToArray(), TimeSpan.FromMinutes(5), cancellation));
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            if (File.Exists(copy)) File.Delete(copy);
            Directory.Delete(directory, recursive: false);
        }
    }
}
