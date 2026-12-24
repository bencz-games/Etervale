using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xna.Framework;
using PristonTale.Assets;

namespace PristonTale.Engine3D.Rendering;

// Offline prepared material pixels: the version covers decoding, opacity and mip rules, not the GPU color space.
internal sealed class CookedTextureStore
{
    internal const string Profile = "etervale-material-v1";
    private const int HeaderSize = 128;
    private const int MaximumDimension = 8192;
    private const long MaximumPixels = 64_000_000;
    private readonly string _root;
    private readonly bool _enabled;
    private int _hits;
    private int _astcHits;
    private int _misses;
    private int _rejected;

    internal readonly record struct Identity(string Key, string SourceSha256);

    internal CookedTextureStore(string assetRoot)
    {
        _root = Path.Combine(assetRoot, "cooked", Profile);
        _enabled = Directory.Exists(_root);
    }

    internal string Summary => FormatSummary(string.Empty);

    internal string FormatSummary(string prefix) => $"{prefix}enabled={_enabled} {prefix}hits={_hits} {prefix}misses={_misses} {prefix}rejected={_rejected} {prefix}astc_hits={_astcHits}";

    internal static Identity Identify(string directory, string path, string opacity)
    {
        var sourceHash = FileHash(path);
        var requested = !string.IsNullOrWhiteSpace(opacity);
        var alphaPath = requested ? PristonTextureLoader.ResolvePath(directory, opacity) : string.Empty;
        if (string.Equals(path, alphaPath, StringComparison.OrdinalIgnoreCase))
        {
            alphaPath = string.Empty;
        }

        var maskHash = alphaPath.Length == 0 ? string.Empty : FileHash(alphaPath);
        var identity = string.Join('\n', Profile, Path.GetExtension(path).ToLowerInvariant(), sourceHash,
            requested ? "opacity" : "none", alphaPath.Length == 0 ? string.Empty : Path.GetExtension(alphaPath).ToLowerInvariant(), maskHash);
        return new Identity(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant(), sourceHash);
    }

    internal static string FileHash(string path)
    {
        using var stream = AssetFiles.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal PristonTextureLoader.PreparedTexture TryRead(string directory, string sourcePath, string opacity, Func<int, int, int, bool> supportsAstc = null)
    {
        if (!_enabled)
        {
            return null;
        }

        try
        {
            var identity = Identify(directory, sourcePath, opacity);
            if (supportsAstc is not null)
            {
                var astcPath = Path.Combine(_root, identity.Key + ".ktx");
                if (File.Exists(astcPath))
                {
                    try
                    {
                        using var astcStream = File.OpenRead(astcPath);
                        var astc = ReadAstc(astcStream, ReadChecksum(astcPath), supportsAstc);
                        if (astc is not null)
                        {
                            Interlocked.Increment(ref _hits);
                            Interlocked.Increment(ref _astcHits);
                            return astc;
                        }
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        Interlocked.Increment(ref _rejected);
                    }
                }
            }

            var path = Path.Combine(_root, identity.Key + ".dds");
            if (!File.Exists(path))
            {
                Interlocked.Increment(ref _misses);
                return null;
            }

            using var stream = File.OpenRead(path);
            var texture = ReadDds(stream, ReadChecksum(path));
            Interlocked.Increment(ref _hits);
            return texture;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Interlocked.Increment(ref _rejected);
            return null;
        }
    }

    private static string ReadChecksum(string path)
    {
        var checksumPath = path + ".sha256";
        if (new FileInfo(checksumPath).Length > 128)
        {
            throw new InvalidDataException("Invalid cooked texture checksum.");
        }

        return File.ReadAllText(checksumPath).Trim();
    }

    internal static int AstcLevelBytes(int width, int height) => checked(((width + 3) / 4) * ((height + 3) / 4) * 16);

    // Restricted KTX 1: little-endian 2D ASTC 4x4 LDR, no arrays, metadata or generated mips.
    // The consumer selects UNORM or sRGB, exactly as with the prepared RGBA8 cache.
    internal static PristonTextureLoader.PreparedTexture ReadAstc(Stream stream, string checksum, Func<int, int, int, bool> supportsAstc)
    {
        if (checksum.Length != 64)
        {
            throw new InvalidDataException("Invalid ASTC checksum.");
        }

        var header = new byte[64];
        stream.ReadExactly(header);
        uint Field(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(offset, 4));
        ReadOnlySpan<byte> magic = [0xab, 0x4b, 0x54, 0x58, 0x20, 0x31, 0x31, 0xbb, 0x0d, 0x0a, 0x1a, 0x0a];
        if (!header.AsSpan(0, 12).SequenceEqual(magic) || Field(12) != 0x04030201 || Field(16) != 0 || Field(20) != 1
            || Field(24) != 0 || Field(28) != 0x93b0 || Field(32) != 0x1908 || Field(44) != 0
            || Field(48) != 0 || Field(52) != 1 || Field(60) != 0 || !ValidDimensions(Field(36), Field(40)))
        {
            throw new InvalidDataException("Invalid ASTC KTX header.");
        }

        var width = (int)Field(36);
        var height = (int)Field(40);
        var count = PristonMipChain.LevelCount(width, height);
        long length = header.Length;
        for (var level = 0; level < count; level++)
        {
            length += 4 + AstcLevelBytes(Math.Max(1, width >> level), Math.Max(1, height >> level));
        }

        if (Field(56) != count || stream.Length != length)
        {
            throw new InvalidDataException("Incomplete ASTC mip chain.");
        }

        if (!supportsAstc(width, height, count))
        {
            return null;
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        var levels = new byte[count][];
        Span<byte> size = stackalloc byte[4];
        for (var level = 0; level < count; level++)
        {
            var expected = AstcLevelBytes(Math.Max(1, width >> level), Math.Max(1, height >> level));
            stream.ReadExactly(size);
            if (BinaryPrimitives.ReadUInt32LittleEndian(size) != expected)
            {
                throw new InvalidDataException("Invalid ASTC mip size.");
            }

            hash.AppendData(size);
            var payload = new byte[expected];
            stream.ReadExactly(payload);
            hash.AppendData(payload);
            levels[level] = payload;
        }

        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(checksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cooked ASTC checksum differs.");
        }

        return new PristonTextureLoader.PreparedTexture(width, height, [], levels);
    }

    internal static bool ValidDimensions(long width, long height) => width is > 0 and <= MaximumDimension
        && height is > 0 and <= MaximumDimension && width * height <= MaximumPixels;

    // Classic DDS, uncompressed RGBA8, a complete tightly packed 2D mip chain. Color is RGBA on supported little-endian hosts.
    internal static PristonTextureLoader.PreparedTexture ReadDds(Stream stream, string checksum)
    {
        if (!BitConverter.IsLittleEndian || checksum.Length != 64)
        {
            throw new InvalidDataException("Unsupported cooked texture encoding.");
        }

        var header = new byte[HeaderSize];
        stream.ReadExactly(header);
        uint Field(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(offset, 4));
        if (!header.AsSpan(0, 4).SequenceEqual("DDS "u8) || Field(4) != 124 || Field(76) != 32 || Field(80) != 0x41
            || Field(84) != 0 || Field(88) != 32 || Field(92) != 0x000000ff || Field(96) != 0x0000ff00
            || Field(100) != 0x00ff0000 || Field(104) != 0xff000000 || Field(24) != 0 || Field(112) != 0)
        {
            throw new InvalidDataException("Invalid RGBA8 DDS header.");
        }

        var height = Field(12);
        var width = Field(16);
        if (!ValidDimensions(width, height) || Field(20) != width * 4)
        {
            throw new InvalidDataException("Invalid cooked texture dimensions.");
        }

        var count = PristonMipChain.LevelCount((int)width, (int)height);
        var flags = count > 1 ? 0x0002100fu : 0x0000100fu;
        var caps = count > 1 ? 0x00401008u : 0x00001000u;
        if (Field(8) != flags || Field(28) != count || Field(108) != caps)
        {
            throw new InvalidDataException("Incomplete cooked mip chain.");
        }

        long bytes = HeaderSize;
        for (var level = 0; level < count; level++)
        {
            bytes += (long)Math.Max(1u, width >> level) * Math.Max(1u, height >> level) * 4;
        }

        if (stream.Length != bytes)
        {
            throw new InvalidDataException("Invalid cooked DDS payload length.");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        var levels = new Color[count][];
        for (var level = 0; level < count; level++)
        {
            var pixels = new Color[checked((int)(Math.Max(1u, width >> level) * Math.Max(1u, height >> level)))];
            var payload = MemoryMarshal.AsBytes(pixels.AsSpan());
            stream.ReadExactly(payload);
            hash.AppendData(payload);
            levels[level] = pixels;
        }

        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(checksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cooked DDS checksum differs.");
        }

        return new PristonTextureLoader.PreparedTexture((int)width, (int)height, levels);
    }
}
