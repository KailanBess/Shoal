using Aquarium.Linux.Core;
using Shoal.Utilities.Core;
using System.Text;
using System.Text.Json;
using FishTank.Linux.Core;

if (args.Length == 2 && args[0] == "--ui-fixture")
{
    string fixture = Path.GetFullPath(args[1]); if (!Path.IsPathFullyQualified(args[1]) || !Directory.Exists(fixture)) throw new ArgumentException("Choose an existing isolated UI fixture directory.");
    string dataRoot = Path.Combine(fixture, "capture-source"); Directory.CreateDirectory(Path.Combine(dataRoot, "AquariumLinux"));
    HubFiles.WriteNew(Path.Combine(dataRoot, "AquariumLinux", "preferences-v1.json"), Encoding.UTF8.GetBytes("{\"Version\":1,\"Records\":[{\"Background\":\"Slate\",\"Accent\":\"Blue\",\"Compact\":true,\"Favorites\":[],\"FutureRecord\":\"recovered-保存\"}]}"));
    SuiteRecords.Capture(dataRoot, Path.Combine(fixture, "encrypted-fixture"), "Generated UI fixture passphrase");
    Console.WriteLine("Created generated isolated encrypted UI fixture."); return;
}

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
var repository = RepositoryPackages.Parse(0, "extra/firefox 145.0-1 [installed]\n    Fast browser\ncachyos/firefox 145.0-2\n    Optimized browser\n", "");
Check(repository.State == Availability.Available && repository.Packages.Length == 2 && repository.Packages[0].Target == "extra/firefox" && repository.Packages[0].Description == "Fast browser", "observed repository identities retain distinct sources and descriptions");
Check(RepositoryPackages.Parse(1, "", "").State == Availability.Available, "empty repository match observation");
Check(RepositoryPackages.Parse(1, "", "database error").State == Availability.Unavailable, "failed repository query never becomes no matches");
Check(RepositoryPackages.Parse(0, "extra/firefox 1-1\nextra/firefox 1-1\n", "").State == Availability.Unknown, "duplicate repository result refused");
Check(RepositoryPackages.Parse(0, "extra/--root=/ 1-1\n", "").State == Availability.Unknown, "malformed repository identity refused");
Check(RepositoryPackages.Parse(0, new string('x', 131073), "").State == Availability.Unknown, "bounded repository response");
var searchArguments = RepositoryPackages.SearchArguments("libc++ editor");
Check(searchArguments[^2] == "libc\\+\\+" && searchArguments[^1] == "editor" && searchArguments.Contains("--") && !searchArguments.Contains("--refresh"), "repository search uses literal bounded argv and never refreshes");
try { RepositoryPackages.SearchArguments("test; command"); throw new Exception("invalid repository search accepted"); } catch (InvalidDataException) { checks++; }
try { RepositoryPackages.Validate(new("extra", "--root", "1", "")); throw new Exception("option package accepted"); } catch (InvalidDataException) { checks++; }
if (!OperatingSystem.IsLinux()) Check((await PackageObservations.QueryAsync(package, CancellationToken.None)).State == Availability.Unsupported, "unsupported platform");
Check(Suite.Apps.Single(a => a.Name == "Device Inventory").Package == "deviceinventory-shoal", "actual split utility package identity");
Check(HubPreferences.Valid(new(Favorites: ["fishnet-shoal"])), "typed favorite");
Check(!HubPreferences.Valid(new(Favorites: ["fishnet-shoal", "fishnet-shoal"])), "duplicate favorite refused");
Check(!HubPreferences.Valid(new(Favorites: ["--root=/"])), "outside catalog favorite refused");
Check(!HubPreferences.Valid(new("Future", Favorites: [])), "future palette refused");
string temporary = Path.Combine(Path.GetTempPath(), "aquarium-checks-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temporary);
try
{
    string data = Path.Combine(temporary, "data"); Directory.CreateDirectory(Path.Combine(data, "AquariumLinux"));
    string record = Path.Combine(data, "AquariumLinux", "preferences-v1.json");
    File.WriteAllText(record, "{\"Version\":1,\"Records\":[{\"Background\":\"Ocean\",\"Accent\":\"Mint\",\"Compact\":false,\"Favorites\":[],\"FutureRecord\":{\"name\":\"保存🐟\"}}],\"FutureRoot\":true}", new UTF8Encoding(false));
    using (var store = new RecordFile<HubPreferences>(record, HubPreferences.Valid, 1))
    {
        store.Save([store.Records[0] with { Compact = true }]);
        using var document = JsonDocument.Parse(File.ReadAllBytes(record));
        Check(document.RootElement.GetProperty("FutureRoot").GetBoolean() && document.RootElement.GetProperty("Records")[0].GetProperty("FutureRecord").GetProperty("name").GetString() == "保存🐟", "preference unknown fields preserved");
        File.AppendAllText(record, " "); byte[] changed = File.ReadAllBytes(record);
        try { store.Save([store.Records[0]]); throw new Exception("outside edit overwritten"); } catch (IOException) { Check(File.ReadAllBytes(record).SequenceEqual(changed), "outside preference edit preserved"); }
    }
    byte[] source = File.ReadAllBytes(record);
    string nested = Path.Combine(data, "FishBowl", "Launcher", "corner-v1.json"); Directory.CreateDirectory(Path.GetDirectoryName(nested)!); File.WriteAllText(nested, "{\"Version\":1,\"Records\":[{\"Enabled\":true,\"Unknown\":\"kept\"}]}");
    string backup = Path.Combine(temporary, "encrypted"); const string password = "fixture-only strong passphrase";
    var captured = SuiteRecords.Capture(data, backup, password);
    Check(captured.Records.Length == 2 && File.Exists(Path.Combine(backup, "manifest.aqr")) && !File.Exists(Path.Combine(backup, "manifest.json")), "encrypted manifest and known records only");
    string restored = Path.Combine(temporary, "restored");
    try { SuiteRecords.Restore(backup, restored, "incorrect fixture passphrase"); throw new Exception("bad password accepted"); } catch (InvalidDataException) { Check(!Directory.Exists(restored), "wrong password publishes no recovery directory"); }
    SuiteRecords.Restore(backup, restored, password);
    Check(File.ReadAllBytes(Path.Combine(restored, "AquariumLinux", "preferences-v1.json")).SequenceEqual(source), "exact bytes and unknown fields restored");
    Check(File.ReadAllBytes(record).SequenceEqual(source), "active profile unchanged");
    Check(File.ReadAllBytes(Path.Combine(restored, "FishBowl", "Launcher", "corner-v1.json")).SequenceEqual(File.ReadAllBytes(nested)), "known nested launcher records preserve exact bytes");
    var recoveredLaunch = SuiteRecords.ReviewLaunch("aquarium-shoal", restored);
    Check(!recoveredLaunch.UseShellExecute && recoveredLaunch.FileName == "/usr/bin/aquarium" && recoveredLaunch.ArgumentList.Count == 0 && recoveredLaunch.Environment["XDG_DATA_HOME"] == restored && recoveredLaunch.Environment["FISHNET_DATA_ROOT"] == Path.Combine(restored, "FishNet"), "recovered instance uses explicit separate roots and fixed executable without shell");
    try { SuiteRecords.ReviewLaunch("/bin/other", restored); throw new Exception("outside launch accepted"); } catch (InvalidDataException) { checks++; }
    try { SuiteRecords.Restore(backup, restored, password); throw new Exception("existing directory overwritten"); } catch (IOException) { checks++; }
    byte[] envelope = File.ReadAllBytes(Path.Combine(backup, "00000000.aqr")); envelope[^1] ^= 1; File.WriteAllBytes(Path.Combine(backup, "00000000.aqr"), envelope);
    string tampered = Path.Combine(temporary, "tampered");
    try { SuiteRecords.Restore(backup, tampered, password); throw new Exception("tampered record accepted"); } catch (InvalidDataException) { Check(!Directory.Exists(tampered), "tampered record publishes no directory"); }
    using (var canceled = new CancellationTokenSource())
    { canceled.Cancel(); try { SuiteRecords.Capture(data, Path.Combine(temporary, "canceled"), password, canceled.Token); throw new Exception("cancellation ignored"); } catch (OperationCanceledException) { Check(!Directory.Exists(Path.Combine(temporary, "canceled")), "cancellation publishes no final directory"); } }
    var malicious = captured with { Records = [captured.Records[0] with { App = "../outside" }] };
    string maliciousPlain = Path.Combine(temporary, "malicious.json"); File.WriteAllBytes(maliciousPlain, JsonSerializer.SerializeToUtf8Bytes(malicious));
    string maliciousBackup = Path.Combine(temporary, "malicious-backup"); Directory.CreateDirectory(maliciousBackup); Recovery.Create(maliciousPlain, Path.Combine(maliciousBackup, "manifest.aqr"), password);
    try { SuiteRecords.Restore(maliciousBackup, Path.Combine(temporary, "malicious-restored"), password); throw new Exception("traversal accepted"); } catch (InvalidDataException) { checks++; }
    byte[] report = HubFiles.Support(new Dictionary<string, PackageObservation> { ["fishnet-shoal"] = new(Availability.Installed, "/private/path/password", "0.1-1"), ["private-name"] = new(Availability.Installed, "secret") },
        [new(DateTimeOffset.UtcNow, "app-opened") { Extra = new() { ["secret"] = JsonSerializer.SerializeToElement("do-not-export") } }]);
    string text = Encoding.UTF8.GetString(report);
    Check(!text.Contains("private") && !text.Contains("secret") && !text.Contains("do-not-export") && text.Contains("fishnet-shoal"), "support projects fixed fields without errors or extensions");
    string export = Path.Combine(temporary, "support.json"); HubFiles.WriteNew(export, report);
    try { HubFiles.WriteNew(export, []); throw new Exception("support export overwritten"); } catch (IOException) { Check(File.ReadAllBytes(export).SequenceEqual(report), "new export refuses overwrite"); }
    Check(Directory.EnumerateDirectories(temporary, "*.stage").Count() == 0, "owned staging directories cleaned after failure and cancellation");
    if (!OperatingSystem.IsWindows()) Check((File.GetUnixFileMode(Path.Combine(restored, "AquariumLinux", "preferences-v1.json")) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0, "recovered record is private");
}
finally { Directory.Delete(temporary, true); }
Console.WriteLine($"{checks} Aquarium Linux package, profile, export and authenticated suite recovery checks passed.");
