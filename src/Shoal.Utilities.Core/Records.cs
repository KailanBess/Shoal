using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;

namespace Shoal.Utilities.Core;

public static class Paths
{
    public static string DataRoot(string app)
    {
        string? xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrEmpty(xdg) && !Path.IsPathFullyQualified(xdg)) throw new IOException("XDG_DATA_HOME must be an absolute path.");
        return Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share") : xdg, app);
    }
    public static string Regular(string path)
    {
        string full = Path.GetFullPath(path); RefuseLinks(full);
        if (!File.Exists(full) || (File.GetAttributes(full) & (FileAttributes.Directory | FileAttributes.Device)) != 0)
            throw new IOException("Select an existing regular file.");
        if (OperatingSystem.IsLinux() && (statx(-100, full, 0x900, 1, out var status) != 0 || (status.Mask & 1) == 0 || (status.Mode & 0xf000) != 0x8000))
            throw new IOException("The selected path is not an observed regular file.");
        return full;
    }
    // Linux statx ABI: fixed-width fields, 256-byte buffer; see statx(2).
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxStat { [FieldOffset(0)] public uint Mask; [FieldOffset(28)] public ushort Mode; }
    [DllImport("libc", SetLastError = true)]
    private static extern int statx(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out LinuxStat result);
    public static void RefuseLinks(string path)
    {
        string? current = Path.GetFullPath(path);
        while (current != null)
        {
            // LinkTarget also detects dangling links, for which File.Exists returns false.
            if (new FileInfo(current).LinkTarget != null || new DirectoryInfo(current).LinkTarget != null ||
                ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Linked paths are not supported for this operation.");
            current = Path.GetDirectoryName(current);
        }
    }
    public static string Hash(string path)
    {
        using var input = new FileStream(Regular(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(input));
    }
}

public sealed class RecordDocument<T>
{
    [JsonRequired] public int Version { get; set; } = 1;
    [JsonRequired] public List<T> Records { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

// Independent profiles, version refusal, cooperative writer lease and atomic publication.
public sealed class RecordFile<T> : IDisposable
{
    public string Path { get; }
    private readonly FileStream lease;
    private readonly Func<T, bool> valid;
    private readonly int maximumRecords;
    private bool disposed;
    private RecordDocument<T> document;
    private string? observed;
    public IReadOnlyList<T> Records => document.Records.AsReadOnly();
    public RecordFile(string path, Func<T, bool> valid, int maximumRecords = 10000)
    {
        if (maximumRecords is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(maximumRecords));
        Path = System.IO.Path.GetFullPath(path); this.valid = valid; this.maximumRecords = maximumRecords;
        Paths.RefuseLinks(Path); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        Paths.RefuseLinks(Path + ".lease");
        lease = new FileStream(Path + ".lease", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (File.Exists(Path))
            {
                var bytes = ReadBounded(); observed = Convert.ToHexString(SHA256.HashData(bytes));
                using (var parsed = JsonDocument.Parse(bytes)) RejectDuplicates(parsed.RootElement);
                document = JsonSerializer.Deserialize<RecordDocument<T>>(bytes) ?? throw new InvalidDataException("Empty record document.");
            }
            else document = new();
            Validate(document);
        }
        catch { lease.Dispose(); throw; }
    }
    private byte[] ReadBounded()
    {
        Paths.Regular(Path);
        using var input = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > 8 * 1024 * 1024) throw new InvalidDataException("Record file is too large; it has been preserved.");
        using var output = new MemoryStream(); var buffer = new byte[8192]; int count;
        while ((count = input.Read(buffer)) != 0)
        { if (output.Length + count > 8 * 1024 * 1024) throw new InvalidDataException("Record file grew beyond its limit."); output.Write(buffer, 0, count); }
        return output.ToArray();
    }
    private void Validate(RecordDocument<T> value)
    {
        if (value.Version != 1 || value.Records == null || value.Records.Count > maximumRecords || value.Records.Any(r => r == null || !valid(r)))
            throw new InvalidDataException("Unsupported or invalid records were preserved. Restore a known-good backup before editing.");
    }
    private static void RejectDuplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            { if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate record fields were preserved without editing."); RejectDuplicates(property.Value); }
        }
        else if (element.ValueKind == JsonValueKind.Array) foreach (var item in element.EnumerateArray()) RejectDuplicates(item);
    }
    public void Save(IEnumerable<T> records)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var next = new RecordDocument<T> { Records = records.ToList(), Extra = document.Extra }; Validate(next);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next, new JsonSerializerOptions { WriteIndented = true });
        if (bytes.Length > 8 * 1024 * 1024) throw new InvalidDataException("Records exceed the supported size.");
        Paths.RefuseLinks(Path);
        string? current = File.Exists(Path) ? Convert.ToHexString(SHA256.HashData(ReadBounded())) : null;
        if (current != observed) throw new IOException("Records changed outside this window. Close and reopen before editing; current bytes were preserved.");
        string temporary = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                output.Write(bytes); output.Flush(true);
            }
            Paths.RefuseLinks(Path); File.Move(temporary, Path, true);
            observed = Convert.ToHexString(SHA256.HashData(bytes)); document = next;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public void Dispose() { disposed = true; lease.Dispose(); }
}

public sealed record DeviceRecord(string Name, string Serial, string Receipt, DateOnly? Warranty, DateOnly? Maintenance)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(DeviceRecord d) => !string.IsNullOrWhiteSpace(d.Name) && d.Name.Length <= 150 && d.Serial != null && d.Serial.Length <= 200 &&
        d.Receipt != null && d.Receipt.Length <= 4096 && (d.Receipt.Length == 0 || System.IO.Path.IsPathFullyQualified(d.Receipt));
}
public sealed record WorkspaceApp(string Executable, string[] Arguments)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(WorkspaceApp a) => a.Executable != null && System.IO.Path.IsPathFullyQualified(a.Executable) && a.Executable.Length <= 4096 &&
        a.Arguments != null && a.Arguments.Length <= 100 && a.Arguments.All(s => s != null && s.Length <= 4096 && !s.Contains('\0'));
    public System.Diagnostics.ProcessStartInfo ReviewLaunch()
    {
        if (!Valid(this)) throw new InvalidDataException("Invalid application record.");
        string executable = Paths.Regular(Executable);
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(executable) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0)
            throw new IOException("The selected file is not executable.");
        var start = new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(executable)! };
        foreach (string arg in Arguments) start.ArgumentList.Add(arg);
        return start;
    }
}
public sealed record WorkspaceRecord(string Name, WorkspaceApp[] Apps)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public static bool Valid(WorkspaceRecord w) => !string.IsNullOrWhiteSpace(w.Name) && w.Name.Length <= 100 && w.Apps != null && w.Apps.Length is > 0 and <= 100 && w.Apps.All(a => a != null && WorkspaceApp.Valid(a));
}
