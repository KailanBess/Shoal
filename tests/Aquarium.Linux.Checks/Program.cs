using Aquarium.Linux.Core;

var checks = 0;
void Check(bool result, string name) { if (!result) throw new Exception(name); checks++; }
const string package = "fishbowl-shoal";
Check(PackageObservations.ParsePackage(package, 0, "fishbowl-shoal 1.33.0-1\n", "").State == Availability.Installed, "installed observation");
Check(PackageObservations.ParsePackage(package, 1, "", "error: package 'fishbowl-shoal' was not found\n").State == Availability.NotInstalled, "missing observation");
Check(PackageObservations.ParsePackage(package, 1, "", "error: could not open database").State == Availability.Unavailable, "failure must not become missing");
Check(PackageObservations.ParsePackage(package, 0, "other 1.0\n", "").State == Availability.Unknown, "wrong package");
Check(PackageObservations.ParsePackage(package, 0, "fishbowl-shoal 1.0 extra\n", "").State == Availability.Unknown, "malformed package");
Check(PackageObservations.ParsePackage(package, 0, new string('x', 4097), "").State == Availability.Unknown, "oversized package");
Check(PackageObservations.ParseUpdates(2, "", "").State == Availability.Available, "documented empty update code");
Check(PackageObservations.ParseUpdates(1, "", "mirror unavailable").State == Availability.Unavailable, "update failure must not become up-to-date");
Check(PackageObservations.ParseUpdates(0, "", "").State == Availability.Unknown, "empty successful updates unknown");
Check(PackageObservations.ParseUpdates(0, "linux 6.1-1 -> 6.2-1\n", "").Packages.Count == 1, "available update");
Check(PackageObservations.ParseUpdates(0, "linux 6.1-1 -> 6.2-1\nlinux 6.1-1 -> 6.2-1\n", "").State == Availability.Unknown, "duplicate update");
Check(PackageObservations.ParseUpdates(0, "linux ?? -> 6.2-1\n", "").State == Availability.Unknown, "unknown version");
Check(PackageObservations.ParseUpdates(0, new string('x', 131073), "").State == Availability.Unknown, "oversized update response");
try { PackageObservations.ParsePackage("--root=/", 0, "", ""); throw new Exception("accepted option as package"); } catch (ArgumentException) { checks++; }
Check(Suite.Apps.Count == 7 && Suite.Apps.Select(app => app.Package).Distinct().Count() == 7, "fixed suite identities");
foreach (var (name, packageName, executable) in new[]
{
    ("Reef", "fileorganizer-shoal", "/usr/bin/fileorganizer"),
    ("Sonar", "deviceinventory-shoal", "/usr/bin/deviceinventory"),
    ("Current", "workspacelauncher-shoal", "/usr/bin/workspacelauncher")
})
{
    Check(Suite.Apps.Any(app => app.Name == name && app.Package == packageName && app.Executable == executable),
        $"catalog matches the installed {name} package and launcher");
}
if (!OperatingSystem.IsLinux()) Check((await PackageObservations.QueryAsync(package, CancellationToken.None)).State == Availability.Unsupported, "unsupported platform");
Console.WriteLine($"{checks} Aquarium Linux package-observation checks passed.");
