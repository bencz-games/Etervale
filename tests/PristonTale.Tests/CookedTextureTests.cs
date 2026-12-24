using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Rendering;

namespace PristonTale.Tests;

internal static class CookedTextureTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("cooked ASTC KTX preserves block chains and rejects malformed data", AstcAsync);
        yield return ("cooked RGBA8 DDS preserves every mip and rejects corruption", ReadAsync);
        yield return ("cooked texture identity changes with source and opacity", IdentityAsync);
        yield return ("cooked material store reads matching variants and falls back on missing or stale data", StoreAsync);
    }

    private static byte[] AstcFixture()
    {
        var bytes = new byte[64 + 4 + 64 + 4 + 16 + 4 + 16];
        ReadOnlySpan<byte> magic = [0xab, 0x4b, 0x54, 0x58, 0x20, 0x31, 0x31, 0xbb, 0x0d, 0x0a, 0x1a, 0x0a];
        magic.CopyTo(bytes);
        void Write(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
        Write(12, 0x04030201);
        Write(20, 1);
        Write(28, 0x93b0);
        Write(32, 0x1908);
        Write(36, 7);
        Write(40, 5);
        Write(52, 1);
        Write(56, 3);
        Write(64, 64);
        Write(132, 16);
        Write(152, 16);
        bytes[68] = 123;
        bytes[136] = 45;
        bytes[156] = 67;
        return bytes;
    }

    private static Task AstcAsync()
    {
        var bytes = AstcFixture();
        var checksum = Convert.ToHexString(SHA256.HashData(bytes));
        var texture = CookedTextureStore.ReadAstc(new MemoryStream(bytes), checksum, (w, h, m) => w == 7 && h == 5 && m == 3);
        Assert.True(texture is not null && texture.MipCount == 3 && texture.Levels.Length == 0, "wrong ASTC mip chain");
        Assert.True(texture.AstcLevels[0].Length == 64 && texture.AstcLevels[1].Length == 16 && texture.AstcLevels[2].Length == 16, "wrong block sizes");
        Assert.True(texture.AstcLevels[0][0] == 123 && texture.AstcLevels[1][0] == 45 && texture.AstcLevels[2][0] == 67, "block payload changed");
        Assert.True(CookedTextureStore.ReadAstc(new MemoryStream(bytes), checksum, (_, _, _) => false) is null, "unsupported ASTC accepted");
        bytes[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => CookedTextureStore.ReadAstc(new MemoryStream(bytes), checksum, (_, _, _) => true), "corrupt blocks accepted");
        bytes[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => CookedTextureStore.ReadAstc(new MemoryStream(bytes[..^1]), checksum, (_, _, _) => true), "truncated ASTC accepted");
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(132, 4), 15);
        Assert.Throws<InvalidDataException>(() => CookedTextureStore.ReadAstc(new MemoryStream(bytes), Convert.ToHexString(SHA256.HashData(bytes)), (_, _, _) => true), "wrong mip size accepted");
        return Task.CompletedTask;
    }

    private static byte[] DdsFixture()
    {
        var bytes = new byte[128 + 16 + 4];
        "DDS "u8.CopyTo(bytes);
        void Write(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
        Write(4, 124);
        Write(8, 0x0002100f);
        Write(12, 2);
        Write(16, 2);
        Write(20, 8);
        Write(28, 2);
        Write(76, 32);
        Write(80, 0x41);
        Write(88, 32);
        Write(92, 0x000000ff);
        Write(96, 0x0000ff00);
        Write(100, 0x00ff0000);
        Write(104, 0xff000000);
        Write(108, 0x00401008);
        for (var index = 128; index < bytes.Length; index++)
        {
            bytes[index] = (byte)(index - 127);
        }

        return bytes;
    }

    private static Task ReadAsync()
    {
        var bytes = DdsFixture();
        var checksum = Convert.ToHexString(SHA256.HashData(bytes));
        var texture = CookedTextureStore.ReadDds(new MemoryStream(bytes), checksum);
        Assert.True(texture.Width == 2 && texture.Height == 2 && texture.Levels.Length == 2, "wrong dimensions or mip count");
        Assert.True(texture.Levels[0][0] == new Color(1, 2, 3, 4) && texture.Levels[1][0] == new Color(17, 18, 19, 20), "wrong channel order");
        bytes[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => CookedTextureStore.ReadDds(new MemoryStream(bytes), checksum), "corrupt pixels accepted");
        bytes[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => CookedTextureStore.ReadDds(new MemoryStream(bytes[..^1]), checksum), "truncated DDS accepted");
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28, 4), 1);
        Assert.Throws<InvalidDataException>(() => CookedTextureStore.ReadDds(new MemoryStream(bytes), Convert.ToHexString(SHA256.HashData(bytes))),
            "incomplete mip chain accepted");
        return Task.CompletedTask;
    }

    private static Task StoreAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "etervale-cooked-" + Guid.NewGuid().ToString("N"));
        var profile = Path.Combine(root, "cooked", CookedTextureStore.Profile);
        Directory.CreateDirectory(profile);
        try
        {
            var source = Path.Combine(root, "test.bmp");
            File.WriteAllBytes(source, [1, 2, 3]);
            var store = new CookedTextureStore(root);
            Assert.True(store.TryRead(root, source, "") is null, "missing cooked variant did not fall back");
            var identity = CookedTextureStore.Identify(root, source, "");
            var target = Path.Combine(profile, identity.Key + ".dds");
            var bytes = DdsFixture();
            File.WriteAllBytes(target, bytes);
            File.WriteAllText(target + ".sha256", Convert.ToHexString(SHA256.HashData(bytes)));
            var result = store.TryRead(root, source, "");
            Assert.True(result is not null && result.Levels[1][0] == new Color(17, 18, 19, 20), "matching cooked variant was not loaded");
            Assert.True(store.TryRead(root, source, "missing-mask.bmp") is null, "different opacity request reused DDS");
            File.WriteAllBytes(source, [3, 2, 1]);
            Assert.True(store.TryRead(root, source, "") is null, "stale source reused DDS");
            File.WriteAllBytes(source, [1, 2, 3]);
            bytes[^1] ^= 1;
            File.WriteAllBytes(target, bytes);
            Assert.True(store.TryRead(root, source, "") is null, "corrupt DDS did not fall back");
            Assert.True(store.FormatSummary("cooked_") == "cooked_enabled=True cooked_hits=1 cooked_misses=3 cooked_rejected=1 cooked_astc_hits=0", "wrong counters");
            var astc = AstcFixture();
            var astcPath = Path.Combine(profile, identity.Key + ".ktx");
            File.WriteAllBytes(astcPath, astc);
            File.WriteAllText(astcPath + ".sha256", Convert.ToHexString(SHA256.HashData(astc)));
            Assert.True(store.TryRead(root, source, "", (_, _, _) => true)?.AstcLevels?.Length == 3, "ASTC was not preferred");
            File.WriteAllBytes(target, DdsFixture());
            var unsupported = store.TryRead(root, source, "", (_, _, _) => false);
            Assert.True(unsupported is not null && unsupported.AstcLevels is null, "unsupported ASTC did not fall back");
            astc[^1] ^= 1;
            File.WriteAllBytes(astcPath, astc);
            var fallback = store.TryRead(root, source, "", (_, _, _) => true);
            Assert.True(fallback is not null && fallback.AstcLevels is null, "corrupt ASTC did not fall back to DDS");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task IdentityAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "etervale-cooked-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "test.bmp");
            var mask = Path.Combine(root, "mask.bmp");
            File.WriteAllBytes(source, [1, 2, 3]);
            File.WriteAllBytes(mask, [4, 5, 6]);
            var plain = CookedTextureStore.Identify(root, source, "");
            var masked = CookedTextureStore.Identify(root, source, "mask.bmp");
            Assert.True(plain != masked, "opacity variant collided");
            File.WriteAllBytes(mask, [7, 8, 9]);
            Assert.True(masked != CookedTextureStore.Identify(root, source, "mask.bmp"), "changed mask reused stale DDS");
            File.WriteAllBytes(source, [3, 2, 1]);
            Assert.True(plain != CookedTextureStore.Identify(root, source, ""), "changed source reused stale DDS");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        return Task.CompletedTask;
    }
}
