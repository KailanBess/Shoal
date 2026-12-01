using System.Text.RegularExpressions;

namespace Aquarium.Linux.Core;

public sealed record RepositoryPackage(string Repository, string Name, string Version, string Description)
{ public string Target => Repository + "/" + Name; }
public sealed record RepositorySearch(Availability State, RepositoryPackage[] Packages, string Detail);
public sealed record RepositoryInfo(Availability State, string Text, string Detail);

public static partial class RepositoryPackages
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryId();
    [GeneratedRegex("^[a-z0-9][a-z0-9@+_.-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageId();
    [GeneratedRegex("^(?<repo>[A-Za-z0-9][A-Za-z0-9_.-]{0,63})/(?<name>[a-z0-9][a-z0-9@+_.-]{0,199}) (?<version>[A-Za-z0-9+_.:~\\-]{1,96})(?: .*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Header();
    public static void Validate(RepositoryPackage package)
    {
        if (package.Repository == null || !RepositoryId().IsMatch(package.Repository) || package.Name == null || !PackageId().IsMatch(package.Name))
            throw new InvalidDataException("Choose an observed repository/package identity.");
    }
    public static string[] SearchArguments(string query)
    {
        query = query.Trim();
        if (query.Length is < 1 or > 64 || query.Any(c => !(char.IsAsciiLetterOrDigit(c) || " @_+.-".Contains(c)))) throw new InvalidDataException("Search with 1–64 letters, digits, spaces, @, underscores, dots, plus signs or hyphens.");
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Replace(".", "\\.").Replace("+", "\\+")).ToArray();
        return ["--color", "never", "--config", "/etc/pacman.conf", "--sync", "--search", "--", .. terms];
    }
    public static RepositorySearch Parse(int code, string output, string error)
    {
        if (output.Length > 131072 || error.Length > 4096 || output.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))) return new(Availability.Unknown, [], "Repository response exceeded its format or size limits. Narrow the search.");
        if (code == 1 && string.IsNullOrWhiteSpace(output) && string.IsNullOrWhiteSpace(error)) return new(Availability.Available, [], "No matches in the currently cached repository databases.");
        if (code != 0 || !string.IsNullOrWhiteSpace(error)) return new(Availability.Unavailable, [], "Repository databases could not be searched. This does not establish that a package is unavailable.");
        var packages = new List<RepositoryPackage>(); var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in output.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length == 0) continue;
            if (char.IsWhiteSpace(line[0]))
            {
                if (packages.Count == 0 || packages[^1].Description.Length + line.Length > 4096) return new(Availability.Unknown, [], "Repository descriptions were not recognized.");
                packages[^1] = packages[^1] with { Description = (packages[^1].Description + " " + line.Trim()).Trim() }; continue;
            }
            var match = Header().Match(line);
            if (!match.Success || packages.Count >= 500) return new(Availability.Unknown, [], "Repository response was not recognized or exceeded 500 matches. Narrow the search.");
            var item = new RepositoryPackage(match.Groups["repo"].Value, match.Groups["name"].Value, match.Groups["version"].Value, "");
            if (!identities.Add(item.Target)) return new(Availability.Unknown, [], "Duplicate repository identities were refused.");
            packages.Add(item);
        }
        return packages.Count == 0 ? new(Availability.Unknown, [], "An empty successful repository response was not recognized.") :
            new(Availability.Available, packages.ToArray(), "Observed cached repository metadata. The authenticated terminal reviews current versions, dependencies and signatures before any transaction.");
    }
    public static async Task<RepositorySearch> Search(string query, CancellationToken token)
    {
        string[] arguments = SearchArguments(query);
        if (!OperatingSystem.IsLinux()) return new(Availability.Unsupported, [], "Repository search requires native Linux pacman.");
        try { var result = await PackageObservations.RunAsync("/usr/bin/pacman", arguments, 131072, TimeSpan.FromSeconds(20), token); return Parse(result.Code, result.Output, result.Error); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
        { return new(Availability.Unavailable, [], "Pacman or its repository databases are unavailable, or the search timed out."); }
    }
    public static async Task<RepositoryInfo> Info(RepositoryPackage package, CancellationToken token)
    {
        Validate(package);
        if (!OperatingSystem.IsLinux()) return new(Availability.Unsupported, "", "Package metadata requires native Linux pacman.");
        try
        {
            var result = await PackageObservations.RunAsync("/usr/bin/pacman", ["--color", "never", "--config", "/etc/pacman.conf", "--sync", "--info", "--", package.Target], 65536, TimeSpan.FromSeconds(20), token);
            if (result.Code != 0 || !string.IsNullOrWhiteSpace(result.Error) || string.IsNullOrWhiteSpace(result.Output) || result.Output.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                return new(Availability.Unavailable, "", "The selected repository package could not be reviewed.");
            return new(Availability.Available, result.Output, "Read-only cached repository metadata; the terminal rechecks the actual transaction.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
        { return new(Availability.Unavailable, "", "Package metadata is unavailable or the query timed out."); }
    }
    public static async Task<PackageObservation> Installed(RepositoryPackage package, CancellationToken token)
    {
        Validate(package);
        if (!OperatingSystem.IsLinux()) return new(Availability.Unsupported, "Local package observation requires native Linux pacman.");
        try
        {
            var result = await PackageObservations.RunAsync("/usr/bin/pacman", ["--color", "never", "--config", "/etc/aquarium/pacman-query.conf", "--query", "--", package.Name], 4096, TimeSpan.FromSeconds(5), token);
            return PackageObservations.ParsePackage(package.Name, result.Code, result.Output, result.Error);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
        { return new(Availability.Unavailable, "Local package observation is unavailable or timed out."); }
    }
}
