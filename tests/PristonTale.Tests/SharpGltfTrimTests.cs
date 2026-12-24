using System.Buffers.Binary;
using System.Text.Json;
using SharpGLTF.Memory;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;

namespace PristonTale.Tests;

internal static class SharpGltfTrimTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("glTF unknown JSON extension survives a round trip with the original Core identity", UnknownExtensionAsync);
        yield return ("glTF KTX2 header recognition reads the identifier and rejects short headers", Ktx2HeaderAsync);
    }

    private static Task UnknownExtensionAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "priston-gltf-extension-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            const string json = """
                {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"test"}],"extensionsUsed":["ETV_test_trim"],"extensions":{"ETV_test_trim":{"nested":{"items":[1,true,"text",null,{"n":-2.5}]}}}}
                """;
            var input = Path.Combine(directory, "in.gltf");
            var output = Path.Combine(directory, "out.gltf");
            File.WriteAllText(input, json);
            var name = typeof(ModelRoot).Assembly.GetName();
            Assert.True(name.Name == "SharpGLTF.Core" && name.GetPublicKeyToken() is { } token && Convert.ToHexString(token) == "6F8B67557D279FE6",
                "SharpGLTF public assembly identity changed");
            var model = ModelRoot.Load(input, new ReadSettings { Validation = ValidationMode.Skip });
            model.SaveGLTF(output, new WriteSettings { Validation = ValidationMode.Skip });
            using var original = JsonDocument.Parse(json);
            using var saved = JsonDocument.Parse(File.ReadAllBytes(output));
            var expected = original.RootElement.GetProperty("extensions").GetProperty("ETV_test_trim");
            var actual = saved.RootElement.GetProperty("extensions").GetProperty("ETV_test_trim");
            Assert.True(JsonElement.DeepEquals(expected, actual), "Unknown extension JSON changed");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task Ktx2HeaderAsync()
    {
        // Header recognition is not image decoding; no claim is made that this fixture contains KTX2 image data.
        var header = new byte[48];
        byte[] identifier = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
        identifier.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), 4);
        Assert.True(new MemoryImage(header).IsKtx2, "KTX2 identifier was not recognized");
        Assert.True(!new MemoryImage(header[..47]).IsKtx2, "Truncated header was accepted");
        header[0] = 0;
        Assert.True(!new MemoryImage(header).IsKtx2, "Invalid KTX2 identifier was accepted");
        return Task.CompletedTask;
    }
}
