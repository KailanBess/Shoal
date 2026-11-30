using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FishTank.Linux.Core;

public sealed record RecoveryInfo(int Version, string Name, int Bytes, string Sha256, DateTimeOffset CreatedUtc);

public static class Recovery
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("FTLNX001");
    public const int Iterations = 600000;
    private const int Header = 44, Tag = 16, MaximumPlain = LocalFiles.MaximumRecordBytes + 4100;

    private static void JsonRecord(byte[] data)
    {
        using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) throw new InvalidDataException("Select a JSON record object or array.");
    }
    private static void Password(string password, bool creating)
    {
        if (password.Length > 1024 || password.Length < (creating ? 12 : 1)) throw new InvalidDataException(creating ? "Use a recovery passphrase of at least 12 characters." : "Enter the recovery passphrase.");
    }
    private static void Name(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name != Path.GetFileName(name) || name.Any(char.IsControl) || name.Contains('/') || name.Contains('\\') || name is "." or "..")
            throw new InvalidDataException("Invalid stored record name.");
    }

    public static RecoveryInfo Create(string source, string destination, string password, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        Password(password, creating: true);
        if (!string.Equals(Path.GetExtension(source), ".json", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Recovery accepts selected JSON records, not executable or system files.");
        var record = LocalFiles.Read(source);
        byte[]? plain = null, key = null;
        try
        {
            JsonRecord(record.Bytes); string name = Path.GetFileName(source); Name(name);
            var info = new RecoveryInfo(1, name, record.Bytes.Length, Convert.ToHexString(SHA256.HashData(record.Bytes)), DateTimeOffset.UtcNow);
            byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(info);
            if (metadata.Length > 4096) throw new InvalidDataException("Recovery metadata exceeds its limit.");
            plain = new byte[4 + metadata.Length + record.Bytes.Length];
            BinaryPrimitives.WriteInt32LittleEndian(plain, metadata.Length);
            metadata.CopyTo(plain, 4); record.Bytes.CopyTo(plain, 4 + metadata.Length);
            byte[] envelope = new byte[Header + Tag + plain.Length];
            Magic.CopyTo(envelope, 0); BinaryPrimitives.WriteInt32LittleEndian(envelope.AsSpan(8), Iterations);
            RandomNumberGenerator.Fill(envelope.AsSpan(12, 16)); RandomNumberGenerator.Fill(envelope.AsSpan(28, 12));
            BinaryPrimitives.WriteInt32LittleEndian(envelope.AsSpan(40), plain.Length);
            key = Rfc2898DeriveBytes.Pbkdf2(password, envelope.AsSpan(12, 16), Iterations, HashAlgorithmName.SHA256, 32);
            using (var cipher = new AesGcm(key, Tag)) cipher.Encrypt(envelope.AsSpan(28, 12), plain, envelope.AsSpan(Header + Tag), envelope.AsSpan(Header, Tag), envelope.AsSpan(0, Header));
            cancellation.ThrowIfCancellationRequested();
            LocalFiles.PublishNew(destination, envelope);
            return info;
        }
        finally { CryptographicOperations.ZeroMemory(record.Bytes); if (plain != null) CryptographicOperations.ZeroMemory(plain); if (key != null) CryptographicOperations.ZeroMemory(key); }
    }

    private static (RecoveryInfo Info, byte[] Data) Open(string path, string password)
    {
        Password(password, creating: false);
        byte[] envelope = LocalFiles.Read(path, MaximumPlain + Header + Tag).Bytes;
        byte[]? plain = null, key = null;
        try
        {
            if (envelope.Length < Header + Tag || !envelope.AsSpan(0, 8).SequenceEqual(Magic) || BinaryPrimitives.ReadInt32LittleEndian(envelope.AsSpan(8)) != Iterations)
                throw new InvalidDataException("Unsupported recovery format.");
            int length = BinaryPrimitives.ReadInt32LittleEndian(envelope.AsSpan(40));
            if (length < 4 || length > MaximumPlain || envelope.Length != Header + Tag + length) throw new InvalidDataException("Invalid recovery length.");
            key = Rfc2898DeriveBytes.Pbkdf2(password, envelope.AsSpan(12, 16), Iterations, HashAlgorithmName.SHA256, 32);
            plain = new byte[length];
            using (var cipher = new AesGcm(key, Tag)) cipher.Decrypt(envelope.AsSpan(28, 12), envelope.AsSpan(Header + Tag), envelope.AsSpan(Header, Tag), plain, envelope.AsSpan(0, Header));
            int count = BinaryPrimitives.ReadInt32LittleEndian(plain);
            if (count < 1 || count > 4096 || count > plain.Length - 4) throw new InvalidDataException("Invalid authenticated metadata.");
            var info = JsonSerializer.Deserialize<RecoveryInfo>(plain.AsSpan(4, count)) ?? throw new InvalidDataException("Missing recovery metadata.");
            Name(info.Name);
            byte[] data = plain.AsSpan(4 + count).ToArray();
            try
            {
                if (info.Version != 1 || info.Bytes != data.Length || data.Length > LocalFiles.MaximumRecordBytes || info.Sha256 != Convert.ToHexString(SHA256.HashData(data))) throw new InvalidDataException("Authenticated record metadata differs.");
                JsonRecord(data);
                return (info, data);
            }
            catch { CryptographicOperations.ZeroMemory(data); throw; }
        }
        catch (CryptographicException) { throw new InvalidDataException("Recovery passphrase or backup authentication failed."); }
        finally { if (plain != null) CryptographicOperations.ZeroMemory(plain); if (key != null) CryptographicOperations.ZeroMemory(key); }
    }

    public static RecoveryInfo Verify(string path, string password)
    { var opened = Open(path, password); try { return opened.Info; } finally { CryptographicOperations.ZeroMemory(opened.Data); } }
    public static RecoveryInfo Restore(string path, string destination, string password, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!string.Equals(Path.GetExtension(destination), ".json", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Restore to a new JSON record file.");
        var opened = Open(path, password);
        try { cancellation.ThrowIfCancellationRequested(); LocalFiles.PublishNew(destination, opened.Data); return opened.Info; }
        finally { CryptographicOperations.ZeroMemory(opened.Data); }
    }
}
