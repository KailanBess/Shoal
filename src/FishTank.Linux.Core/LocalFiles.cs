using Microsoft.Win32.SafeHandles;
using Shoal.Utilities.Core;
using System.Runtime.InteropServices;

namespace FishTank.Linux.Core;

public sealed record LocalRecord(byte[] Bytes, uint? Owner, uint? Group, ushort? Mode);

public static class LocalFiles
{
    public const int MaximumRecordBytes = 8 * 1024 * 1024;
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxStat
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(20)] public uint Owner;
        [FieldOffset(24)] public uint Group;
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(40)] public ulong Size;
    }
    [DllImport("libc", SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int statx(int fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out LinuxStat result);
    [DllImport("libc")] public static extern uint geteuid();

    public static LocalRecord Read(string path, int maximum = MaximumRecordBytes)
    {
        string full = Paths.Regular(path);
        uint? owner = null, group = null; ushort? mode = null;
        FileStream stream;
        if (OperatingSystem.IsLinux())
        {
            // O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC: refuse a final linked/special
            // file even if it changed between path review and descriptor open.
            int fd = open(full, 0x20000 | 0x800 | 0x80000);
            if (fd < 0) throw new IOException("Could not open the selected regular file.");
            var handle = new SafeFileHandle((nint)fd, ownsHandle: true);
            if (statx(fd, "", 0x1000, 0x203, out var observed) != 0 || (observed.Mask & 0x203) != 0x203 || (observed.Mode & 0xf000) != 0x8000 || observed.Size > (ulong)maximum)
            { handle.Dispose(); throw new IOException("Expected a bounded regular file."); }
            owner = observed.Owner; group = observed.Group; mode = observed.Mode;
            stream = new FileStream(handle, FileAccess.Read);
        }
        else stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        using (stream)
        using (var result = new MemoryStream())
        {
            if (stream.Length > maximum) throw new IOException("Selected file exceeds the record limit.");
            var buffer = new byte[65536]; int read;
            try
            {
                while ((read = stream.Read(buffer)) != 0)
                {
                    if (result.Length + read > maximum) throw new IOException("Selected file grew beyond its limit.");
                    result.Write(buffer, 0, read);
                }
                return new(result.ToArray(), owner, group, mode);
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer); System.Security.Cryptography.CryptographicOperations.ZeroMemory(result.GetBuffer().AsSpan(0, (int)result.Length)); }
        }
    }

    public static void PublishNew(string destination, byte[] content)
    {
        string full = Path.GetFullPath(destination);
        Paths.RefuseLinks(full);
        string parent = Path.GetDirectoryName(full) ?? throw new IOException("Select a destination directory.");
        if (!Directory.Exists(parent) || File.Exists(full) || Directory.Exists(full)) throw new IOException("Choose a new destination; existing files are preserved.");
        string temporary = Path.Combine(parent, ".fishtank-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (OperatingSystem.IsLinux()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temporary, options)) { output.Write(content); output.Flush(flushToDisk: true); }
            File.Move(temporary, full, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
