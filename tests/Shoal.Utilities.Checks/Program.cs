using Shoal.Utilities.Core;
using FileOrganizer;
using System.Text.Json;
using System.Diagnostics;

string root = Path.Combine(Path.GetTempPath(), "shoal-utility-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root); int checks = 0;
void Check(bool result, string name) { if (!result) throw new Exception("FAILED: " + name); checks++; }
void Refuses(Action action, string name) { bool refused = false; try { action(); } catch (Exception e) when (e is IOException or InvalidDataException or JsonException or ArgumentException or UnauthorizedAccessException or ObjectDisposedException) { refused = true; } Check(refused, name); }
async Task RefusesAsync(Func<Task> action, string name) { bool refused = false; try { await action(); } catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or ArgumentException) { refused = true; } Check(refused, name); }
string Fixture(string name, string contents) { string path = Path.Combine(root, name); File.WriteAllText(path, contents); return path; }
try
{
    string? originalXdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
    try
    {
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", "");
        Check(Paths.DataRoot("Generated") == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "Generated"), "empty XDG data home uses the standard absolute fallback");
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(root, "data"));
        Check(Paths.DataRoot("Generated") == Path.Combine(root, "data", "Generated"), "explicit absolute data root retained");
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", "relative-data");
        Refuses(() => Paths.DataRoot("Generated"), "relative data root never redirects writes to the working directory");
    }
    finally { Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdg); }
    string records = Path.Combine(root, "inventory.json");
    var device = new DeviceRecord("Generated fixture", "serial", "", new DateOnly(2027, 1, 1), null);
    using (var data = new RecordFile<DeviceRecord>(records, DeviceRecord.Valid))
    {
        data.Save([device]); Check(data.Records.Single() == device, "save/reload state");
        Refuses(() => { using var second = new RecordFile<DeviceRecord>(records, DeviceRecord.Valid); }, "exclusive profile lease");
    }
    using (var data = new RecordFile<DeviceRecord>(records, DeviceRecord.Valid)) Check(data.Records.Single().Warranty == device.Warranty, "dates survive disk roundtrip");
    File.WriteAllText(records, "{\"Version\":1,\"FutureEnvelope\":{\"kept\":42},\"Records\":[{\"Name\":\"Generated fixture\",\"Serial\":\"\",\"Receipt\":\"\",\"Warranty\":null,\"Maintenance\":null,\"FutureRecord\":[1,2]}]}");
    using (var data = new RecordFile<DeviceRecord>(records, DeviceRecord.Valid)) data.Save([data.Records[0] with { Name = "Edited" }]);
    using (var json = JsonDocument.Parse(File.ReadAllText(records)))
    {
        Check(json.RootElement.GetProperty("FutureEnvelope").GetProperty("kept").GetInt32() == 42, "unknown envelope preserved");
        Check(json.RootElement.GetProperty("Records")[0].GetProperty("FutureRecord").GetArrayLength() == 2, "unknown record fields preserved");
    }
    foreach (string invalid in new[] { "{}", "{\"Version\":2,\"Records\":[]}", "{\"Version\":1.5,\"Records\":[]}", "{\"Version\":true,\"Records\":[]}", "{\"Version\":1,\"Records\":null}", "{\"Version\":1,\"Records\":[null]}", "broken" })
    {
        File.WriteAllText(records, invalid); Refuses(() => { using var data = new RecordFile<DeviceRecord>(records, DeviceRecord.Valid); }, "corrupt/future records refused");
        Check(File.ReadAllText(records) == invalid, "refused bytes preserved");
    }
    File.Delete(records);
    string duplicate = "{\"Version\":1,\"Version\":1,\"Records\":[]}"; File.WriteAllText(records, duplicate);
    Refuses(() => { using var data = new RecordFile<DeviceRecord>(records, DeviceRecord.Valid); }, "duplicate schema fields refused");
    Check(File.ReadAllText(records) == duplicate, "duplicate-field bytes preserved"); File.Delete(records);
    using (var data = new RecordFile<DeviceRecord>(records, DeviceRecord.Valid, 1))
    {
        Refuses(() => data.Save([device, device]), "record limit"); data.Save([device]);
        File.WriteAllText(records, "external edit"); Refuses(() => data.Save([device with { Name = "Lost edit" }]), "external change conflict");
        Check(File.ReadAllText(records) == "external edit", "external bytes preserved");
    }
    Check(!DeviceRecord.Valid(device with { Receipt = "relative" }), "receipt references must be absolute");
    string app = OperatingSystem.IsLinux() ? "/usr/bin/true" : Environment.ProcessPath!;
    var workspace = new WorkspaceApp(app, ["a b", "$(no-shell)", "--literal"]);
    var launch = workspace.ReviewLaunch();
    Check(!launch.UseShellExecute && launch.ArgumentList.SequenceEqual(workspace.Arguments), "arguments remain exact without shell expansion");
    Check(!WorkspaceRecord.Valid(new("", [workspace])) && !WorkspaceRecord.Valid(new("x", [])), "workspace validation");
    Refuses(() => new WorkspaceApp(Path.Combine(root, "missing"), []).ReviewLaunch(), "missing executable refused before launch");
    string source = Fixture("a.txt", "original"); string targetFolder = Path.Combine(root, "destination"); Directory.CreateDirectory(targetFolder);
    var plan = await FileMoves.PreviewAsync([source], "prefix-", targetFolder);
    Check(File.ReadAllText(source) == "original" && !File.Exists(plan[0].Destination), "preview changes no file");
    var moved = await FileMoves.ApplyAsync(plan, Path.Combine(root, "Recovery"));
    Check(!File.Exists(source) && File.ReadAllText(plan[0].Destination) == "original", "verified move publishes destination");
    Check(File.ReadAllText(moved.Journal).Contains("\"State\":\"Moved\"") && File.ReadAllText(moved.Journal).Contains("Complete"), "durable progress journal");
    await FileMoves.ApplyAsync(FileMoves.UndoPlan(moved.Completed), Path.Combine(root, "Recovery"));
    Check(File.ReadAllText(source) == "original" && !File.Exists(plan[0].Destination), "session undo restores original");
    var changed = await FileMoves.PreviewAsync([source], "changed-", null); File.WriteAllText(source, "new data");
    await RefusesAsync(() => FileMoves.ApplyAsync(changed, Path.Combine(root, "Recovery")), "source changed after preview");
    Check(File.ReadAllText(source) == "new data" && !File.Exists(changed[0].Destination), "changed source preserved");
    var collision = await FileMoves.PreviewAsync([source], "collision-", null); File.WriteAllText(collision[0].Destination, "do not replace");
    await RefusesAsync(() => FileMoves.ApplyAsync(collision, Path.Combine(root, "Recovery")), "late destination collision");
    Check(File.ReadAllText(collision[0].Destination) == "do not replace" && File.Exists(source), "destination and source retained");
    var canceled = await FileMoves.PreviewAsync([source], "canceled-", null); using var cancel = new CancellationTokenSource(); cancel.Cancel();
    await RefusesAsync(() => FileMoves.ApplyAsync(canceled, Path.Combine(root, "Recovery"), cancel.Token), "move cancellation");
    Check(File.Exists(source) && !File.Exists(canceled[0].Destination), "cancellation before publication preserves source");
    string secondSource = Fixture("b.txt", "second"); var partial = await FileMoves.PreviewAsync([source, secondSource], "partial-", null); File.WriteAllText(secondSource, "changed");
    await RefusesAsync(() => FileMoves.ApplyAsync(partial, Path.Combine(root, "Recovery")), "partial operation stops after changed item");
    Check(!File.Exists(source) && File.Exists(partial[0].Destination) && File.ReadAllText(secondSource) == "changed" && !File.Exists(partial[1].Destination), "partial results explicit in source/destination state");
    await FileMoves.ApplyAsync(FileMoves.UndoPlan([partial[0]]), Path.Combine(root, "Recovery"));
    string copy = Fixture("copy.txt", File.ReadAllText(source));
    var comparison = await FileComparison.CompareAsync([source, copy, secondSource]);
    Check(comparison.Groups.Length == 1 && comparison.Groups[0].Paths.Length == 2 && comparison.Complete, "content duplicates with explicit coverage");
    string report = Path.Combine(root, "comparison.json"); await FileComparison.ExportNewAsync(report, comparison, []);
    await RefusesAsync(() => FileComparison.ExportNewAsync(report, comparison, []), "comparison export refuses overwrite");
    Check(File.ReadAllText(source) == File.ReadAllText(copy), "comparison preserves original content");
    if (OperatingSystem.IsLinux())
    {
        string link = Path.Combine(root, "link"); File.CreateSymbolicLink(link, source);
        Refuses(() => Paths.Regular(link), "symbolic file refused");
        string dangling = Path.Combine(root, "dangling"); File.CreateSymbolicLink(dangling, Path.Combine(root, "absent"));
        Refuses(() => Paths.RefuseLinks(dangling), "dangling symlink refused");
        string fifo = Path.Combine(root, "fifo"); using (var process = Process.Start(new ProcessStartInfo("/usr/bin/mkfifo") { ArgumentList = { fifo } })!) { process.WaitForExit(); Check(process.ExitCode == 0, "generated fifo fixture"); }
        Refuses(() => Paths.Regular(fifo), "fifo refused without opening it");
        var unknown = await FileComparison.CompareAsync([fifo, source]); Check(!unknown.Complete, "special-file comparison remains unknown");
        var reportMode = File.GetUnixFileMode(report);
        Console.WriteLine("Comparison export mode: " + Convert.ToString((int)reportMode, 8));
        Check((reportMode & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite)) == 0,
            "comparison export containing selected paths is readable/writable only by its owner");
        if (Directory.Exists("/dev/shm"))
        {
            string remote = Path.Combine("/dev/shm", "shoal-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(remote);
            try
            {
                var cross = await FileMoves.PreviewAsync([source], null, remote); var result = await FileMoves.ApplyAsync(cross, Path.Combine(root, "Recovery"));
                Check(!File.Exists(source) && File.ReadAllText(cross[0].Destination) == File.ReadAllText(copy), "cross-filesystem verified copy/delete");
                await FileMoves.ApplyAsync(FileMoves.UndoPlan(result.Completed), Path.Combine(root, "Recovery")); Check(File.Exists(source), "cross-filesystem undo");
            }
            finally { Directory.Delete(remote, true); }
        }
    }
    Check(!Directory.EnumerateFiles(root, ".shoal-move-*", SearchOption.AllDirectories).Any(), "temporary move files cleaned");
    Console.WriteLine($"Passed {checks} utility record, workspace, comparison and file-move checks using generated fixtures only.");
}
finally { Directory.Delete(root, true); }

