using FishTank.Linux.Core;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

if (args.Length == 2 && args[0] == "--ui-fixture")
{
    string path = Path.GetFullPath(args[1]);
    if (!Directory.Exists(path) || !Path.GetFileName(path).StartsWith("fishtank-ui-", StringComparison.Ordinal)) throw new IOException("Expected a new named UI fixture directory.");
    string selected = Path.Combine(path, "record.json");
    LocalFiles.PublishNew(selected, System.Text.Encoding.UTF8.GetBytes("{\"Version\":1,\"Records\":[],\"generatedFixture\":true}"));
    Recovery.Create(selected, Path.Combine(path, "record.ftrecovery"), "Generated isolated fixture passphrase 2026");
    Console.WriteLine("Generated isolated UI recovery fixture.");
    return;
}

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); passed++; }
void Refused(Action action, string name) { try { action(); } catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or JsonException) { passed++; return; } throw new Exception("Unexpected acceptance: " + name); }
string directory = Path.Combine(Path.GetTempPath(), "fishtank-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    string source = Path.Combine(directory, "record.json"), backup = Path.Combine(directory, "record.ftrecovery"), restored = Path.Combine(directory, "restored.json");
    const string password = "Generated isolated fixture passphrase 2026";
    byte[] original = System.Text.Encoding.UTF8.GetBytes("{\"Version\":1,\"unknownFutureField\":{\"文字\":42},\"Records\":[]}");
    File.WriteAllBytes(source, original);
    var info = Recovery.Create(source, backup, password);
    Check(info.Bytes == original.Length && info.Sha256 == Convert.ToHexString(SHA256.HashData(original)), "Published metadata matches exact source bytes");
    Check(Recovery.Verify(backup, password) == info, "Authenticated metadata verifies");
    Recovery.Restore(backup, restored, password);
    Check(File.ReadAllBytes(restored).SequenceEqual(original), "Restore preserves unknown fields and Unicode exactly");
    Refused(() => Recovery.Verify(backup, "Incorrect fixture passphrase"), "Wrong passphrase");
    Refused(() => Recovery.Restore(backup, restored, password), "Existing destination preserved");
    Check(File.ReadAllBytes(restored).SequenceEqual(original), "Existing bytes kept after refusal");
    string second = Path.Combine(directory, "second.ftrecovery"); Recovery.Create(source, second, password);
    Check(!File.ReadAllBytes(second).SequenceEqual(File.ReadAllBytes(backup)), "Independent random salt/nonce");
    byte[] encrypted = File.ReadAllBytes(backup);
    foreach (int offset in new[] { 0, 8, 12, 28, 40, 44, encrypted.Length - 1 })
    {
        byte[] changed = (byte[])encrypted.Clone(); changed[offset] ^= 1;
        string bad = Path.Combine(directory, "tampered-" + offset + ".ftrecovery"); File.WriteAllBytes(bad, changed);
        Refused(() => Recovery.Verify(bad, password), "Header/tag/cipher tampering");
    }
    string truncated = Path.Combine(directory, "truncated.ftrecovery"); File.WriteAllBytes(truncated, encrypted[..^1]);
    Refused(() => Recovery.Verify(truncated, password), "Truncated ciphertext");
    string invalid = Path.Combine(directory, "invalid.json"); File.WriteAllText(invalid, "not json");
    string invalidOutput = Path.Combine(directory, "invalid-output.ftrecovery");
    Refused(() => Recovery.Create(invalid, invalidOutput, password), "Malformed JSON");
    Check(!File.Exists(invalidOutput), "Malformed input never published");
    Refused(() => Recovery.Create(source, second, password), "Existing encrypted backup preserved");
    Refused(() => Recovery.Create(source, Path.Combine(directory, "weak.ftrecovery"), "weak"), "Weak creation passphrase");
    using (var canceled = new CancellationTokenSource())
    {
        canceled.Cancel(); string canceledOutput = Path.Combine(directory, "canceled.ftrecovery");
        try { Recovery.Create(source, canceledOutput, password, canceled.Token); throw new Exception("Canceled publication accepted"); }
        catch (OperationCanceledException) { passed++; }
        Check(!File.Exists(canceledOutput), "Canceled recovery never published");
    }
    Check(LinuxHealth.Memory("MemTotal: 2048 kB\nMemAvailable: 1024 kB\n").State == "Observed", "Valid memory evidence");
    Check(LinuxHealth.Memory("MemTotal: 2048 kB\nMemAvailable: 9999 kB\n").State == "Unknown", "Malformed evidence does not become zero");
    Check(LinuxHealth.Service("Firewall", new(4, "", "permission denied")).State == "Unknown", "Denied service stays unknown");
    Check(FileScanner.Parse(new(2, "", "missing definitions")).State == "Unknown", "Scanner error does not become clean");
    Check(FileScanner.Parse(new(1, "fixture FOUND", "")).State == "Detection reported", "Engine detection exit recognized");
    Check(ArchiveLimits.Review([1, 2, 3, 4]) == null, "Non-ZIP content remains the engine's responsibility");
    Check(ArchiveLimits.Review([80, 75, 3, 4])?.State == "Unknown", "Truncated ZIP metadata cannot become a clean scan");
    using (var zipped = new MemoryStream())
    {
        using (var zip = new System.IO.Compression.ZipArchive(zipped, System.IO.Compression.ZipArchiveMode.Create, true))
        using (var entry = zip.CreateEntry("generated.txt").Open()) entry.Write([1, 2, 3]);
        byte[] validZip = zipped.ToArray();
        Check(ArchiveLimits.Review(validZip) == null, "Bounded ordinary ZIP reaches the native engine");
        byte[] truncatedZip = validZip[..^1];
        Check(ArchiveLimits.Review(truncatedZip)?.State == "Unknown", "Missing ZIP tail is incomplete");
        byte[] encryptedZip = (byte[])validZip.Clone();
        int central = -1;
        for (int i = 0; i <= encryptedZip.Length - 46; i++)
            if (encryptedZip[i] == 80 && encryptedZip[i + 1] == 75 && encryptedZip[i + 2] == 1 && encryptedZip[i + 3] == 2) { central = i; break; }
        Check(central >= 0, "Generated central directory exists");
        encryptedZip[central + 8] |= 1;
        Check(ArchiveLimits.Review(encryptedZip)?.State == "Unknown", "Encrypted ZIP content stays incomplete");
        byte[] oversizedZip = (byte[])validZip.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(oversizedZip.AsSpan(central + 24), 33 * 1024 * 1024);
        Check(ArchiveLimits.Review(oversizedZip)?.State == "Unknown", "Oversized declared ZIP member is refused before expansion");
    }
    foreach (int code in new[] { 0, 1, 2 })
    {
        Check(FileScanner.Parse(new(code, "Heuristics.Limits.Exceeded.MaxFileSize FOUND", "")).State == "Unknown", "A scan limit never becomes a clean scan or a signature detection");
        Check(FileScanner.Parse(new(code, "", "Heuristics.Limits.Exceeded.MaxScanTime")).State == "Unknown", "Scan limits on stderr remain incomplete");
    }
    if (OperatingSystem.IsLinux())
    {
        var local = LocalFiles.Read(source);
        Check(local.Owner == LocalFiles.geteuid(), "Descriptor owner is the actual unprivileged writer");
        CryptographicOperations.ZeroMemory(local.Bytes);
        var snapshot = await LinuxHealth.Collect(CancellationToken.None);
        Check(snapshot.Checks.Any(c => c.Name == "Memory" && c.State == "Observed"), "Actual Linux memory collector");
        Check(snapshot.Checks.Any(c => c.Name == "Application permissions" && c.State == "Unprivileged"), "Actual Linux privilege collector");
        Check((File.GetUnixFileMode(backup) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) == 0, "Encrypted output is private");
        string link = Path.Combine(directory, "linked.json"); File.CreateSymbolicLink(link, source);
        Refused(() => LocalFiles.Read(link), "Linked source");
        string fifo = Path.Combine(directory, "fifo");
        using (var process = Process.Start(new ProcessStartInfo("/usr/bin/mkfifo") { ArgumentList = { fifo } })!) { process.WaitForExit(); Check(process.ExitCode == 0, "Generated FIFO fixture"); }
        var started = Stopwatch.StartNew(); Refused(() => LocalFiles.Read(fifo), "Special file"); Check(started.Elapsed < TimeSpan.FromSeconds(2), "Special file did not block");
        if (File.Exists("/usr/bin/clamscan"))
        {
            const string signatureText = "FishTank generated scanner fixture 2026";
            string sample = Path.Combine(directory, "scanner-sample"), database = Path.Combine(directory, "fixture.ndb");
            File.WriteAllText(sample, signatureText); File.WriteAllText(database, "FishTank.Generated.Fixture:0:*:" + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(signatureText)) + "\n");
            var scan = await FileScanner.Scan(sample, CancellationToken.None, database);
            Check(scan.State == "Detection reported", "Actual installed ClamAV engine recognizes generated fixture signature");
            string archive = Path.Combine(directory, "generated-expansion.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
            using (var entry = zip.CreateEntry("generated-zeros", System.IO.Compression.CompressionLevel.Optimal).Open())
            {
                var block = new byte[1024 * 1024];
                for (int i = 0; i < 33; i++) entry.Write(block);
            }
            Check(new FileInfo(archive).Length < 1024 * 1024, "Bounded compressed archive fixture");
            var limited = await FileScanner.Scan(archive, CancellationToken.None, database);
            Console.WriteLine("Generated archive scan: " + JsonSerializer.Serialize(limited));
            Check(limited.State == "Unknown" && limited.Detail.Contains("not fully scanned", StringComparison.Ordinal), "Generated oversized ZIP member is incomplete before engine expansion: " + limited.State + "; " + limited.Detail);
        }
    }
    Console.WriteLine($"FishTank Linux: {passed} generated-data checks passed; no personal files used.");
}
finally
{
    string resolved = Path.GetFullPath(directory), parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
    if (Path.GetDirectoryName(resolved)?.TrimEnd(Path.DirectorySeparatorChar) != parent || !Path.GetFileName(resolved).StartsWith("fishtank-checks-", StringComparison.Ordinal)) throw new IOException("Refusing unexpected fixture cleanup.");
    if (new DirectoryInfo(resolved).LinkTarget != null) throw new IOException("Refusing linked fixture cleanup.");
    Directory.Delete(resolved, recursive: true);
}
