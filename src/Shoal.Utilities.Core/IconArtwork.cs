using System.Buffers.Binary;

namespace Shoal.Utilities.Core;

public static class IconArtwork
{
    // Existing family ICOs contain PNG frames. Select a bounded original frame;
    // do not depend on the raster decoder supporting the Windows ICO container.
    public static MemoryStream Png(Stream input)
    {
        using var data = new MemoryStream(); var buffer = new byte[8192]; int count;
        while ((count = input.Read(buffer)) != 0) { if (data.Length + count > 2 * 1024 * 1024) throw new InvalidDataException("Icon exceeds 2 MiB."); data.Write(buffer, 0, count); }
        byte[] bytes = data.ToArray(); ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (bytes.Length >= 24 && bytes.AsSpan(0, 8).SequenceEqual(signature)) return Frame(bytes);
        if (bytes.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(bytes) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)) != 1) throw new InvalidDataException("Expected original PNG artwork or a PNG-framed ICO.");
        int frames = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4));
        if (frames is < 1 or > 32 || bytes.Length < 6 + 16 * frames) throw new InvalidDataException("Invalid icon frame table.");
        byte[]? selected = null; int best = int.MaxValue;
        for (int i = 0; i < frames; i++)
        {
            var entry = bytes.AsSpan(6 + 16 * i, 16); uint length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]); uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (offset < 6 + 16 * frames || length < 24 || offset > bytes.Length || length > bytes.Length - offset) throw new InvalidDataException("Invalid icon frame boundary.");
            if (!bytes.AsSpan((int)offset, 8).SequenceEqual(signature)) continue;
            int width = entry[0] == 0 ? 256 : entry[0]; int score = Math.Abs(width - 48);
            if (score < best) { selected = bytes.AsSpan((int)offset, (int)length).ToArray(); best = score; }
        }
        return Frame(selected ?? throw new InvalidDataException("This icon has no supported original PNG frame."));
    }
    private static MemoryStream Frame(byte[] bytes)
    {
        uint width = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)); uint height = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20));
        if (width is < 1 or > 1024 || height is < 1 or > 1024) throw new InvalidDataException("Icon dimensions exceed 1024 pixels.");
        return new MemoryStream(bytes, writable: false);
    }
}
