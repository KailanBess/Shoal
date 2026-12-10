using System.Buffers.Binary;

namespace FishTank.Linux.Core;

// Inspect bounded ZIP metadata without expanding files or constructing an
// unbounded entry list. Other formats remain the native scanner's responsibility.
public static class ArchiveLimits
{
    public static ScanObservation? Review(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 'P' || bytes[1] != 'K' ||
            !((bytes[2] == 3 && bytes[3] == 4) || (bytes[2] == 5 && bytes[3] == 6) || (bytes[2] == 7 && bytes[3] == 8))) return null;
        ScanObservation Incomplete() => new("Unknown", "The selected ZIP exceeds scan limits or has encrypted, split, ZIP64 or malformed metadata. It was not fully scanned. No file was removed or quarantined.");
        uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
        ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
        int end = -1;
        for (int i = bytes.Length - 22; i >= Math.Max(0, bytes.Length - 65557); i--)
            if (U32(i) == 0x06054b50 && i + 22 + U16(i + 20) == bytes.Length) { end = i; break; }
        if (end < 0 || U16(end + 4) != 0 || U16(end + 6) != 0 || U16(end + 8) != U16(end + 10)) return Incomplete();
        int count = U16(end + 10);
        uint length = U32(end + 12), offset = U32(end + 16);
        if (count > 1000 || (long)offset + length != end) return Incomplete();
        int cursor = (int)offset; long total = 0;
        for (int i = 0; i < count; i++)
        {
            if (cursor > end - 46 || U32(cursor) != 0x02014b50 || (U16(cursor + 8) & 1) != 0 || U16(cursor + 34) != 0) return Incomplete();
            uint expanded = U32(cursor + 24), compressed = U32(cursor + 20), local = U32(cursor + 42);
            if (expanded > 32L * 1024 * 1024 || compressed == uint.MaxValue || local >= offset || local > bytes.Length - 30 || U32((int)local) != 0x04034b50) return Incomplete();
            total += expanded;
            if (total > 64L * 1024 * 1024) return Incomplete();
            int next = cursor + 46 + U16(cursor + 28) + U16(cursor + 30) + U16(cursor + 32);
            if (next > end) return Incomplete();
            cursor = next;
        }
        return cursor == end ? null : Incomplete();
    }
}
