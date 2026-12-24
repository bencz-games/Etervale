using System.IO.Compression;
using System.Text;
using Microsoft.Xna.Framework.Content;

namespace PristonTale.Tests;

internal static class XnbReaderTests
{
    private const string ReflectionSwitch = "Etervale.Content.ReflectionReaders";
    private const string Prefix = "Microsoft.Xna.Framework.Content.";
    private const string XnaAssembly = "Microsoft.Xna.Framework, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553";
    private const string CoreAssembly = "mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
    private const string MonoGameAssembly = "MonoGame.Framework, Version=3.8.6.0, Culture=neutral, PublicKeyToken=null";

    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("XNB reader factories accept framework aliases and reject unrelated assemblies", AliasesAsync);
        yield return ("XNB reader factories load primitive and generic content without reflection", BuiltInsAsync);
        yield return ("XNB reader strict mode requires an explicit factory and desktop reflection remains available", CustomAsync);
    }

    private static Task AliasesAsync()
    {
        foreach (var name in new[]
        {
            Prefix + "EffectReader, " + MonoGameAssembly,
            Prefix + "SpriteFontReader, " + XnaAssembly,
            Prefix + "Texture2DReader, Microsoft.Xna.Framework.Graphics, Version=4.0.0.0, Culture=neutral, PublicKeyToken=null",
            Prefix + "ListReader`1[[System.Char, " + CoreAssembly + "]], " + XnaAssembly,
            Prefix + "ListReader`1[[System.Single, System.Runtime, Version=10.0.0.0, Culture=neutral, PublicKeyToken=null]], " + MonoGameAssembly,
            Prefix + "ListReader`1[[Microsoft.Xna.Framework.Rectangle, " + XnaAssembly + "]], " + XnaAssembly,
            Prefix + "ListReader`1[[Microsoft.Xna.Framework.Vector3, " + MonoGameAssembly + "]], " + MonoGameAssembly,
            Prefix + "NullableReader`1[[Microsoft.Xna.Framework.Rectangle, " + XnaAssembly + "]], " + XnaAssembly
        })
        {
            Assert.True(ContentTypeReaderManager.HasTypeCreator(name), "Missing factory: " + name);
        }

        Assert.True(!ContentTypeReaderManager.HasTypeCreator(Prefix + "EffectReader, Other.Framework"), "An unrelated assembly matched a built-in");
        Assert.True(!ContentTypeReaderManager.HasTypeCreator(Prefix + "ListReader`1[[System.Int32, Unrelated]], " + MonoGameAssembly), "An unrelated generic argument matched");
        return Task.CompletedTask;
    }

    private static Task BuiltInsAsync()
    {
        InMode(false, () =>
        {
            var intName = Prefix + "Int32Reader, " + XnaAssembly;
            Assert.True(Load<int>([intName], writer => writer.Write(42)) == 42, "Primitive XNB failed");
            var listName = Prefix + "ListReader`1[[System.Int32, " + CoreAssembly + "]], " + XnaAssembly;
            var list = Load<List<int>>([listName, intName], writer =>
            {
                writer.Write(3);
                writer.Write(7);
                writer.Write(-2);
                writer.Write(19);
            });
            Assert.True(list.SequenceEqual(new[] { 7, -2, 19 }), "Generic XNB failed");
        });
        return Task.CompletedTask;
    }

    private static Task CustomAsync()
    {
        var name = typeof(XnbTestIntReader).AssemblyQualifiedName!;
        InMode(false, () =>
        {
            ContentTypeReaderManager.ClearTypeCreators();
            try
            {
                Assert.True(!ContentTypeReaderManager.HasTypeCreator(name), "Unexpected custom factory");
                try
                {
                    Load<int>([name], writer => writer.Write(12));
                    throw new InvalidOperationException("Factory-only mode accepted an unregistered reader");
                }
                catch (ContentLoadException exception)
                {
                    Assert.True(exception.Message.Contains(name, StringComparison.Ordinal), "Missing reader diagnostic");
                }

                ContentTypeReaderManager.AddTypeCreator(name, static () => new XnbTestIntReader());
                Assert.True(ContentTypeReaderManager.HasTypeCreator(name), "Custom factory was not registered");
                Assert.True(Load<int>([name], writer => writer.Write(12)) == 13, "Custom XNB factory failed");
            }
            finally
            {
                ContentTypeReaderManager.ClearTypeCreators();
            }

            Assert.True(ContentTypeReaderManager.HasTypeCreator(Prefix + "Int32Reader"), "Clearing custom factories removed a built-in");
            Assert.True(!ContentTypeReaderManager.HasTypeCreator(name), "Custom factory was not cleared");
        });
        InMode(true, () =>
        {
            Assert.True(Load<int>([name], writer => writer.Write(12)) == 13, "Desktop reflection fallback failed");
        });
        return Task.CompletedTask;
    }

    private static void InMode(bool enabled, Action action)
    {
        var hadPrevious = AppContext.TryGetSwitch(ReflectionSwitch, out var previous);
        AppContext.SetSwitch(ReflectionSwitch, enabled);
        try
        {
            action();
        }
        finally
        {
            AppContext.SetSwitch(ReflectionSwitch, !hadPrevious || previous);
        }
    }

    private static T Load<T>(string[] names, Action<BinaryWriter> payload)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(new byte[] { (byte)'X', (byte)'N', (byte)'B', (byte)'w', 5, 0 });
            writer.Write(0);
            writer.Write7BitEncodedInt(names.Length);
            foreach (var name in names)
            {
                writer.Write(name);
                writer.Write(0);
            }

            writer.Write7BitEncodedInt(0);
            writer.Write7BitEncodedInt(1);
            payload(writer);
            writer.Flush();
            var length = checked((int)buffer.Length);
            buffer.Position = 6;
            writer.Write(length);
        }

        using var manager = new FixtureContentManager(buffer.ToArray());
        return manager.Load<T>("fixture");
    }

    private sealed class FixtureContentManager(byte[] data) : ContentManager(new EmptyServices())
    {
        protected override Stream OpenStream(string assetName) => new MemoryStream(data, writable: false);
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    // The package builder already verifies the full content inventory and hashes. Read every XNB reader table from
    // that signed package to confirm the same generated content can use the registered factories.
    public static void VerifyArchive(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var files = archive.Entries.Where(static entry => entry.FullName.StartsWith("assets/Content/", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xnb", StringComparison.Ordinal)).OrderBy(static entry => entry.FullName, StringComparer.Ordinal).ToArray();
        if (!files.Any(static entry => entry.FullName == "assets/Content/Fonts/UI.xnb")
            || !files.Any(static entry => entry.FullName.StartsWith("assets/Content/Effects/", StringComparison.Ordinal)))
        {
            throw new InvalidDataException("The APK does not contain the expected font and effects.");
        }

        var readerNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            using var stream = file.Open();
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            if (!reader.ReadBytes(3).SequenceEqual(new byte[] { (byte)'X', (byte)'N', (byte)'B' }))
            {
                throw new InvalidDataException("Invalid XNB header: " + file.FullName);
            }

            reader.ReadByte(); // Platform identifier.
            var version = reader.ReadByte();
            var flags = reader.ReadByte();
            if (version is not (4 or 5) || (flags & 0xC0) != 0 || reader.ReadInt32() != file.Length)
            {
                throw new InvalidDataException("Unexpected XNB version, compression or length: " + file.FullName);
            }

            var count = reader.Read7BitEncodedInt();
            if (count is < 1 or > 255)
            {
                throw new InvalidDataException("Invalid XNB reader count: " + file.FullName);
            }

            for (var index = 0; index < count; index++)
            {
                var name = reader.ReadString();
                if (!ContentTypeReaderManager.HasTypeCreator(name))
                {
                    throw new InvalidDataException(file.FullName + ": no factory for " + name);
                }

                readerNames.Add(name);
                reader.ReadInt32();
            }

            Console.WriteLine($"PASS {file.FullName}: {count} reader entries");
        }

        Console.WriteLine($"PASS XNB reader inventory: {files.Length} files, {readerNames.Count} distinct reader names");
    }
}

public sealed class XnbTestIntReader : ContentTypeReader<int>
{
    protected override int Read(ContentReader input, int existingInstance) => input.ReadInt32() + 1;
}
