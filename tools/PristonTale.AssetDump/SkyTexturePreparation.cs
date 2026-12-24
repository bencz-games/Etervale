using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Xna.Framework;
using PristonTale.Assets;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.Formats;
using PristonTale.Engine3D.Rendering;

namespace PristonTale.AssetDump;

internal static class SkyTexturePreparation
{
    private sealed record Entry(string key, string source, string source_sha256, int width, int height, int mip_count, string prepared_sha256);
    private sealed record Manifest(string format, string profile, IReadOnlyList<Entry> entries);
    private sealed record Issue(string path, string reason);

    public static void Export(string root, string output, bool allMaterials = false)
    {
        root = Path.GetFullPath(root);
        output = Path.GetFullPath(output);
        var relativeOutput = Path.GetRelativePath(root, output);
        if (!Directory.Exists(root) || relativeOutput == "." || !Path.IsPathRooted(relativeOutput)
            && relativeOutput != ".." && !relativeOutput.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Use an existing asset root and an output directory outside it.");
        }

        if (!BitConverter.IsLittleEndian || Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        {
            throw new InvalidOperationException("Use an empty preparation directory on a little-endian host.");
        }

        Directory.CreateDirectory(output);
        var export = new Exporter(root, output);
        var profiles = ExportSky(root, export);
        if (allMaterials)
        {
            ExportMaterials(root, export);
        }

        export.Finish(profiles);
    }

    private static int ExportSky(string root, Exporter export)
    {
        var profiles = PristonSkyManifest.Read(AssetFiles.Combine(root, "Effect/Sky/test32.txt"));
        var reader = new PristonSmdReader();
        var seenModels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in profiles.SelectMany(static profile => profile))
        {
            var relative = PristonSkyLibrary.ModelRelativePath(layer);
            var path = AssetFiles.Resolve(AssetFiles.Combine(root, relative));
            if (!seenModels.Add(path))
            {
                continue;
            }

            var model = reader.ReadModel(path);
            var groups = PristonModelGeometry.BuildGroups(model, Matrix.Identity, layer.Color);
            var materials = groups.Select(group => PristonSkyLibrary.SkyMaterial(relative, model.Materials[group.Key]));
            export.Requests(path, materials);
        }

        return profiles.Count;
    }

    private static IEnumerable<string> EnumerateAssets(string root)
    {
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        var directories = new Stack<string>();
        directories.Push(root);
        while (directories.TryPop(out var directory))
        {
            foreach (var child in Directory.EnumerateDirectories(directory, "*", options).Order(StringComparer.Ordinal))
            {
                if (directory != root || !Path.GetFileName(child).Equals("cooked", StringComparison.OrdinalIgnoreCase))
                {
                    directories.Push(child);
                }
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*", options).Order(StringComparer.Ordinal))
            {
                yield return file;
            }
        }
    }

    private static void ExportMaterials(string root, Exporter export)
    {
        var reader = new PristonSmdReader();
        foreach (var path in EnumerateAssets(root))
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is ".bmp" or ".tga" or ".jpg" or ".jpeg" or ".png")
            {
                export.Prepare(Path.GetDirectoryName(path)!, path, string.Empty);
            }
            else if (extension is ".smd" or ".smb")
            {
                IEnumerable<PristonMaterial> materials;
                try
                {
                    materials = ReadMaterials(reader, path);
                }
                catch (Exception exception) when (IsMalformed(exception))
                {
                    export.Skip(path, $"model/stage: {exception.Message}");
                    continue;
                }

                export.Requests(path, materials);
            }
        }
    }

    private static IEnumerable<PristonMaterial> ReadMaterials(PristonSmdReader reader, string path)
    {
        Span<byte> header = stackalloc byte[SmdLayout.SignatureSize];
        using (var stream = AssetFiles.OpenRead(path))
        {
            stream.ReadExactly(header);
        }

        if (AssetMask.SmdSignature(header).StartsWith(SmdLayout.StagePrefix, StringComparison.Ordinal))
        {
            try
            {
                return PristonMaterialUsage.ForStage(reader.ReadStage(path)).ToArray();
            }
            catch (InvalidDataException)
            {
                // Some model files have a stage signature; the model reader validates their actual layout.
                return PristonMaterialUsage.ForModel(reader.ReadModel(path)).ToArray();
            }
        }

        return PristonMaterialUsage.ForModel(reader.ReadModel(path)).ToArray();
    }

    private static bool IsMalformed(Exception exception) => exception is InvalidDataException or EndOfStreamException
        or ArgumentException or IndexOutOfRangeException or OverflowException;

    private sealed class Exporter(string root, string output)
    {
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private readonly List<Entry> _entries = [];
        private readonly List<Issue> _issues = [];

        public void Requests(string owner, IEnumerable<PristonMaterial> materials)
        {
            var directory = Path.GetDirectoryName(owner)!;
            foreach (var request in PristonTextureLoader.TextureRequests(materials))
            {
                var source = PristonTextureLoader.ResolvePath(directory, request.Name);
                if (source.Length == 0)
                {
                    Skip(owner, $"unresolved texture: {request.Name}");
                    continue;
                }

                Prepare(directory, source, request.Opacity);
            }
        }

        public void Skip(string path, string reason)
        {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            _issues.Add(new Issue(relative, reason));
            Console.Error.WriteLine($"SKIP {relative}: {reason}");
        }

        public void Prepare(string directory, string source, string opacity)
        {
            var sourceRelative = Path.GetRelativePath(root, source).Replace('\\', '/');
            if (Path.IsPathRooted(sourceRelative) || sourceRelative == ".." || sourceRelative.StartsWith("../", StringComparison.Ordinal))
            {
                Skip(source, "texture lies outside the supplied root");
                return;
            }

            var identity = CookedTextureStore.Identify(directory, source, opacity);
            if (!_seen.Add(identity.Key))
            {
                return;
            }

            PristonTextureLoader.PreparedTexture texture;
            try
            {
                texture = PristonTextureLoader.PrepareSource(directory, source, opacity, ConsoleClientLog.Instance);
            }
            catch (Exception exception) when (IsMalformed(exception))
            {
                Skip(source, exception.Message);
                return;
            }

            if (texture.Levels.Length == 0 || !CookedTextureStore.ValidDimensions(texture.Width, texture.Height))
            {
                Skip(source, "invalid texture or dimensions outside the DDS contract");
                return;
            }

            if (CookedTextureStore.Identify(directory, source, opacity) != identity)
            {
                throw new InvalidDataException($"Texture changed during preparation: {source}");
            }

            var prepared = Path.Combine(output, identity.Key + ".rgba");
            using (var stream = File.Create(prepared))
            {
                foreach (var level in texture.Levels)
                {
                    stream.Write(MemoryMarshal.AsBytes(level.AsSpan()));
                }
            }

            _entries.Add(new Entry(identity.Key, sourceRelative, identity.SourceSha256, texture.Width, texture.Height,
                texture.Levels.Length, CookedTextureStore.FileHash(prepared)));
            if (_entries.Count % 500 == 0)
            {
                Console.WriteLine($"Prepared {_entries.Count} texture variants.");
            }
        }

        public void Finish(int profiles)
        {
            if (_entries.Count == 0)
            {
                throw new InvalidDataException("No textures were prepared.");
            }

            var options = new JsonSerializerOptions { WriteIndented = true };
            var manifest = new Manifest("ETERVALE_PREPARED_RGBA_V1", CookedTextureStore.Profile, _entries);
            File.WriteAllText(Path.Combine(output, "issues.json"), JsonSerializer.Serialize(_issues, options));
            File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(manifest, options));
            Console.WriteLine($"Prepared {_entries.Count} texture variants; {profiles} sky profiles; {_issues.Count} issues; original assets untouched.");
        }
    }
}
