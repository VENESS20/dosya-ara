using System.Buffers;
using System.Security.Cryptography;
using System.Text;

namespace DosyaAra.Core.Index;

public sealed record IndexLoadResult(CompactFileIndex? Snapshot, string? Error = null);

/// <summary>Versioned, checksum-verified, atomic index cache; never opens searched file contents.</summary>
public sealed class IndexSnapshotStore
{
    private static readonly byte[] Magic = "DSARIDX2"u8.ToArray();
    private const int Version = 2, HeaderLength = 44;
    private readonly string directory, name;
    private readonly byte[] configuration;
    public string FilePath => Path.Combine(directory, name);
    public IndexSnapshotStore(string filePath, string configurationKey = "")
    {
        string full = Path.GetFullPath(filePath);
        directory = Path.GetDirectoryName(full) ?? throw new ArgumentException("Önbellek dizini gerekli.");
        name = Path.GetFileName(full); IndexCacheDirectory.ValidateName(name);
        configuration = SHA256.HashData(Encoding.UTF8.GetBytes(configurationKey));
    }
    public void Save(CompactFileIndex snapshot, CancellationToken token = default, IUserStateProvider? userState = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot); BackgroundGate.Wait(userState, token);
        snapshot.GetPathOrder(userState, token);
        using var folder = new IndexCacheDirectory(directory, true, token);
        // Refuse a known unsafe target rather than reading or truncating it.
        try { using var existing = folder.Read(name); }
        catch (FileNotFoundException) { }
        using var stream = folder.Create("index-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool committed = false;
        try
        {
            stream.Write(Magic);
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true)) writer.Write(Version);
            stream.Write(configuration); snapshot.WriteData(stream, token, userState);
            long dataEnd = stream.Position;
            byte[] hash = Hash(stream, dataEnd, token, userState); stream.Write(hash); stream.Flush(flushToDisk: true);
            token.ThrowIfCancellationRequested(); folder.Replace(stream.SafeFileHandle, name); committed = true;
        }
        finally { if (!committed) IndexCacheDirectory.RemoveOwnedTemporary(stream.SafeFileHandle); }
    }
    public IndexLoadResult Load(CancellationToken token = default, IUserStateProvider? userState = null)
    {
        BackgroundGate.Wait(userState, token);
        try
        {
            using var folder = new IndexCacheDirectory(directory, false, token);
            using var stream = folder.Read(name);
            if (stream.Length < HeaderLength + 24 + 32 || stream.Length > 512_000_000) throw new InvalidDataException("Önbellek uzunluğu geçersiz.");
            Span<byte> magic = stackalloc byte[8]; stream.ReadExactly(magic);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (!magic.SequenceEqual(Magic) || reader.ReadInt32() != Version) throw new InvalidDataException("Önbellek sürümü tanınmıyor.");
            Span<byte> key = stackalloc byte[32]; stream.ReadExactly(key);
            if (!CryptographicOperations.FixedTimeEquals(key, configuration)) throw new InvalidDataException("Dizin kökleri veya dışlamalar değişti.");
            long dataEnd = stream.Length - 32;
            byte[] actual = Hash(stream, dataEnd, token, userState); Span<byte> stored = stackalloc byte[32]; stream.ReadExactly(stored);
            if (!CryptographicOperations.FixedTimeEquals(actual, stored)) throw new InvalidDataException("Önbellek sağlama toplamı bozuk.");
            stream.Position = HeaderLength; var snapshot = CompactFileIndex.ReadData(stream, token, userState);
            if (stream.Position != dataEnd) throw new InvalidDataException("Beklenmeyen önbellek verisi.");
            return new(snapshot);
        }
        catch (FileNotFoundException) { return new(null); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException)
        { return new(null, e.Message); }
    }
    private static byte[] Hash(Stream stream, long length, CancellationToken token, IUserStateProvider? userState)
    {
        stream.Position = 0;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            while (length > 0)
            {
                BackgroundGate.Wait(userState, token); int take = (int)Math.Min(buffer.Length, length);
                stream.ReadExactly(buffer.AsSpan(0, take)); hash.AppendData(buffer, 0, take); length -= take;
            }
            return hash.GetHashAndReset();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}
