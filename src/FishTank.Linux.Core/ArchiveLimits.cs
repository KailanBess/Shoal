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
        ScanObservation Incomplete() => new("Unknown", "The selected ZIP exceeds scan limits or has unsupported, encrypted, split, ZIP64 or conflicting/malformed metadata. It was not fully scanned. No file was removed or quarantined.");
        uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
        ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
        int end = -1;
        for (int i = bytes.Length - 22; i >= Math.Max(0, bytes.Length - 65557); i--)
            if (U32(i) == 0x06054b50 && i + 22 + U16(i + 20) == bytes.Length) { end = i; break; }
        if (end < 0 || U16(end + 4) != 0 || U16(end + 6) != 0 || U16(end + 8) != U16(end + 10)) return Incomplete();
        int count = U16(end + 10);
        uint length = U32(end + 12), offset = U32(end + 16);
        if (count > 1000 || (long)offset + length != end) return Incomplete();
        bool Extra(int start, int size)
        {
            int limit = start + size;
            while (start < limit)
            {
                if (limit - start < 4) return false;
                int kind = U16(start), length = U16(start + 2);
                // ZIP64 and alternate encryption metadata require an independent
                // layout/parser review, even without sentinel size fields.
                if (kind is 0x0001 or 0x0017 or 0x9901 || length > limit - start - 4) return false;
                start += 4 + length;
            }
            return true;
        }
        int cursor = (int)offset; long total = 0;
        var ranges = new List<(int Start, int End)>(count);
        for (int i = 0; i < count; i++)
        {
            if (cursor > end - 46 || U32(cursor) != 0x02014b50 || U16(cursor + 34) != 0) return Incomplete();
            int flags = U16(cursor + 8), method = U16(cursor + 10);
            // Only stored/deflated, ordinary UTF-8 and optional descriptors are
            // interpreted here. Unknown layouts stay incomplete, never clean.
            if ((flags & ~0x080e) != 0 || method is not (0 or 8) || (method == 0 && (flags & 6) != 0)) return Incomplete();
            uint expanded = U32(cursor + 24), compressed = U32(cursor + 20), local = U32(cursor + 42);
            if (expanded > 32L * 1024 * 1024 || compressed == uint.MaxValue || local >= offset || (long)local + 30 > offset || U32((int)local) != 0x04034b50) return Incomplete();
            total += expanded;
            if (total > 64L * 1024 * 1024) return Incomplete();
            int nameLength = U16(cursor + 28), extraLength = U16(cursor + 30);
            int next = cursor + 46 + nameLength + extraLength + U16(cursor + 32);
            if (next > end || nameLength == 0 || !Extra(cursor + 46 + nameLength, extraLength)) return Incomplete();
            int header = (int)local, localName = U16(header + 26), localExtra = U16(header + 28);
            int payload = header + 30 + localName + localExtra;
            if (payload > offset || localName != nameLength || U16(header + 6) != flags || U16(header + 8) != method ||
                !bytes.AsSpan(header + 30, localName).SequenceEqual(bytes.AsSpan(cursor + 46, nameLength)) ||
                !Extra(header + 30 + localName, localExtra) || (long)payload + compressed > offset ||
                (method == 0 && compressed != expanded)) return Incomplete();
            uint crc = U32(cursor + 16);
            int payloadEnd = payload + (int)compressed;
            if ((flags & 8) == 0)
            {
                if (U32(header + 14) != crc || U32(header + 18) != compressed || U32(header + 22) != expanded) return Incomplete();
            }
            else
            {
                // Streaming writers may leave zero local fields or populate the
                // final values. In either case the following descriptor must
                // agree with the directory, including its expansion limit.
                if ((U32(header + 14) != 0 && U32(header + 14) != crc) ||
                    (U32(header + 18) != 0 && U32(header + 18) != compressed) ||
                    (U32(header + 22) != 0 && U32(header + 22) != expanded)) return Incomplete();
                if ((long)payloadEnd + 12 > offset) return Incomplete();
                int descriptor = payloadEnd;
                if (U32(descriptor) == 0x08074b50) descriptor += 4;
                if ((long)descriptor + 12 > offset || U32(descriptor) != crc ||
                    U32(descriptor + 4) != compressed || U32(descriptor + 8) != expanded) return Incomplete();
                payloadEnd = descriptor + 12;
            }
            ranges.Add((header, payloadEnd));
            cursor = next;
        }
        if (cursor != end) return Incomplete();
        // Reject aliases, overlapping records and unindexed local payloads.
        // Directory order is not required to match physical entry order.
        ranges.Sort((left, right) => left.Start.CompareTo(right.Start));
        int covered = 0;
        foreach (var range in ranges)
        {
            if (range.Start != covered) return Incomplete();
            covered = range.End;
        }
        return covered == offset ? null : Incomplete();
    }
}
