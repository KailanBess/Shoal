using System.Security.Cryptography;
using Shoal.Utilities.Core;

namespace FishNet.Linux.Core;

public sealed record AudioTags(string Title, string Artist, string Album, uint Year, uint Track);
public sealed record TagReview(AudioTags Tags, string Sha256);
// Retains FishNet Windows' TagLib adapter and untouched-original backup semantics.
public static class AudioMetadata
{
    private static void Validate(AudioTags tags)
    {
        if (tags.Title == null || tags.Artist == null || tags.Album == null || tags.Title.Length > 2000 || tags.Artist.Length > 2000 || tags.Album.Length > 2000 || tags.Year > 9999 || tags.Track > 99999)
            throw new InvalidDataException("Tag fields exceed the supported edit bounds. The source is preserved.");
    }
    private static string Source(string path)
    {
        path = Paths.Regular(path);
        if (!Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length > 256L * 1024 * 1024) throw new IOException("Tag editing supports local MP3 files up to 256 MiB.");
        return path;
    }
    public static AudioTags Read(string path)
    {
        using var file = TagLib.File.Create(Source(path)); var tags = new AudioTags(file.Tag.Title ?? "", file.Tag.FirstPerformer ?? "", file.Tag.Album ?? "", file.Tag.Year, file.Tag.Track); Validate(tags); return tags;
    }
    private sealed class MemoryFile(string name, byte[] bytes) : TagLib.File.IFileAbstraction
    {
        public string Name => name;
        public Stream ReadStream => new MemoryStream(bytes, false);
        public Stream WriteStream => throw new IOException("Review input is read only.");
        public void CloseStream(Stream stream) => stream.Dispose();
    }
    public static TagReview Review(string path)
    {
        path = Source(path); using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > 256L * 1024 * 1024) throw new IOException("MP3 exceeds review bounds.");
        var bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes); if (input.ReadByte() != -1) throw new IOException("MP3 changed during review.");
        using var file = TagLib.File.Create(new MemoryFile(path, bytes)); var tags = new AudioTags(file.Tag.Title ?? "", file.Tag.FirstPerformer ?? "", file.Tag.Album ?? "", file.Tag.Year, file.Tag.Track); Validate(tags);
        return new(tags, Convert.ToHexString(SHA256.HashData(bytes)));
    }
    public static async Task<byte[]?> CoverPreview(string path, CancellationToken token)
    {
        using var file = TagLib.File.Create(Source(path)); var picture = file.Tag.Pictures.FirstOrDefault(p => p.MimeType is "image/png" or "image/jpeg");
        if (picture == null) return null; if (picture.Data.Count > 8 * 1024 * 1024) throw new IOException("Recorded cover exceeds 8 MiB.");
        return await VisualMedia.PreviewCover(picture.Data.Data, picture.MimeType, token);
    }
    private static async Task<string> CopyOrHash(string source, string? temporary, CancellationToken token)
    {
        await using var input = new FileStream(Source(source), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
        await using var output = temporary == null ? null : new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
        long length = input.Length, total = 0; var buffer = new byte[81920]; int count; using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while ((count = await input.ReadAsync(buffer, token)) != 0)
        { total += count; if (total > length || total > 256L * 1024 * 1024) throw new IOException("MP3 changed during tag review."); hash.AppendData(buffer, 0, count); if (output != null) await output.WriteAsync(buffer.AsMemory(0, count), token); }
        if (total != length || input.Length != length) throw new IOException("MP3 changed during tag review.");
        if (output != null) { await output.FlushAsync(token); output.Flush(true); }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    public static async Task<string> Save(string source, AudioTags tags, string? cover, CancellationToken token = default, string? reviewedHash = null)
    {
        source = Source(source); Validate(tags); token.ThrowIfCancellationRequested();
        if (cover != null) { cover = Paths.Regular(cover); if (new FileInfo(cover).Length > 8 * 1024 * 1024) throw new IOException("Cover art must be PNG/JPEG up to 8 MiB."); }
        string temporary = Path.Combine(Path.GetDirectoryName(source)!, ".fishnet-tags-" + Guid.NewGuid().ToString("N") + ".mp3"); string backup = source + ".fishnet-backup-" + Guid.NewGuid().ToString("N");
        try
        {
            string original = await CopyOrHash(source, temporary, token);
            if (reviewedHash != null && original != reviewedHash) throw new IOException("The MP3 changed after tag review. Reload tags before editing; existing bytes were preserved.");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(source));
            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested(); using var file = TagLib.File.Create(temporary);
                file.Tag.Title = tags.Title; file.Tag.Performers = [tags.Artist]; file.Tag.Album = tags.Album; file.Tag.Year = tags.Year; file.Tag.Track = tags.Track;
                if (cover != null)
                {
                    var picture = new TagLib.Picture(cover) { Type = TagLib.PictureType.FrontCover };
                    if (picture.MimeType is not ("image/png" or "image/jpeg")) throw new IOException("Choose PNG/JPEG cover art."); file.Tag.Pictures = [picture];
                }
                file.Save();
            }, token);
            token.ThrowIfCancellationRequested();
            if (await CopyOrHash(source, null, token) != original) throw new IOException("The MP3 changed outside this operation. Existing bytes were preserved.");
            Paths.RefuseLinks(source); Paths.RefuseLinks(backup);
            if (File.Exists(backup) || Directory.Exists(backup)) throw new IOException("Backup path already exists.");
            using (var flush = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) flush.Flush(true);
            File.Replace(temporary, source, backup); return backup;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
