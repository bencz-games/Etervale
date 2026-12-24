using System.Diagnostics;
using PristonTale.Assets;

namespace PristonTale.Tests;

internal static class AssetFileTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("an asset reference resolves whatever its letter case, and through folders that differ only in case on a case-sensitive file "
            + "system, the exact spelling first", CaseAsync);
        yield return ("asset resolution tolerates an unlistable ancestor, finds accessible case variants and does not cache misses", RestrictedAncestorAsync);
    }

    private static Task CaseAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "priston-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            if (!CaseSensitive(root))
            {
                Console.WriteLine("  (skipped: no case-sensitive directory here)");
                return Task.CompletedTask;
            }

            Write(root, "char", "npcXms", "zizzyadorii.SMD");
            Write(root, "char", "npcxms", "kadomatsu.smd");
            Write(root, "char", "npcxms", "both.smd");
            Write(root, "char", "npcXms", "both.smd");

            Assert.True(Resolved(root, @"char\npcxms\zizzyadorii.smd") == Path.Combine(root, "char", "npcXms", "zizzyadorii.SMD"),
                "a file in npcXms was not found through npcxms");
            Assert.True(Resolved(root, @"Char\NPCXMS\Kadomatsu.SMD") == Path.Combine(root, "char", "npcxms", "kadomatsu.smd"),
                "a file in npcxms was not found through another case");
            Assert.True(Resolved(root, @"char\npcXms\both.smd") == Path.Combine(root, "char", "npcXms", "both.smd")
                && Resolved(root, @"char\npcxms\both.smd") == Path.Combine(root, "char", "npcxms", "both.smd"),
                "a file in both folders did not resolve to the exact spelling");
            Assert.True(!AssetFiles.Exists(Path.Combine(root, "char", "npcxms", "missing.smd")), "a missing file resolved");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task RestrictedAncestorAsync()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            Console.WriteLine("  (skipped: requires Unix directory permissions)");
            return Task.CompletedTask;
        }

        var root = Path.Combine(Path.GetTempPath(), "priston-assets-restricted-" + Guid.NewGuid().ToString("N"));
        var parent = Path.Combine(root, "data");
        var assets = Path.Combine(parent, "com.etervale.game", "files", "assets");
        Directory.CreateDirectory(assets);
        var originalMode = File.GetUnixFileMode(parent);
        try
        {
            var caseSensitive = CaseSensitive(root);
            Write(assets, "wav", "Effects", "known.wav");
            var known = Path.Combine(assets, "wav", "Effects", "known.wav");
            var missing = Path.Combine(assets, "wav", "Talk");

            // Like Android/data: traversal to our known child works, but listing the parent is denied.
            File.SetUnixFileMode(parent, UnixFileMode.UserExecute);
            try
            {
                _ = Directory.GetFileSystemEntries(parent);
                Console.WriteLine("  (skipped: process can list a directory without read permission)");
                return Task.CompletedTask;
            }
            catch (UnauthorizedAccessException)
            {
                // The permission fixture is active.
            }

            Assert.True(File.Exists(known), "the known descendant must remain accessible");
            Assert.True(AssetFiles.Resolve(known) == known, "the exact descendant was not resolved");
            Assert.True(AssetFiles.Resolve(missing) == missing, "an absent optional directory must keep its requested path");
            Assert.True(!AssetFiles.Exists(missing), "an absent optional directory must not exist");
            Assert.True(AssetFiles.ResolveFile(assets, @"wav\Talk\missing.wav") is null, "a missing voice must not resolve");

            if (caseSensitive)
            {
                Assert.True(Resolved(assets, @"WAV\effects\KNOWN.WAV") == known,
                    "case-insensitive lookup failed below an unlistable ancestor");

                Write(assets, "wav", "npcXms", "voice.wav");
                var blocked = Path.Combine(assets, "wav", "npcxms");
                Directory.CreateDirectory(blocked);
                var blockedMode = File.GetUnixFileMode(blocked);
                try
                {
                    File.SetUnixFileMode(blocked, UnixFileMode.UserExecute);
                    Assert.True(Resolved(assets, @"wav\npcxms\voice.wav") == Path.Combine(assets, "wav", "npcXms", "voice.wav"),
                        "an unlistable exact-case branch must not prevent trying an accessible alternative");
                }
                finally
                {
                    File.SetUnixFileMode(blocked, blockedMode);
                }
            }

            Write(assets, "wav", "Talk", "123.wav");
            Assert.True(AssetFiles.Exists(missing), "an earlier missing directory lookup was cached");
            Assert.True(Resolved(assets, @"wav\Talk\123.wav") == Path.Combine(missing, "123.wav"),
                "a newly supplied voice must resolve without restarting");
        }
        finally
        {
            File.SetUnixFileMode(parent, originalMode);
            Directory.Delete(root, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static string Resolved(string root, string reference) => AssetFiles.ResolveFile(root, reference) ?? "";

    private static void Write(string root, params string[] parts)
    {
        var path = Path.Combine([root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1]);
    }

    // Linux and macOS folders usually are; a Windows folder is when its case-sensitive attribute can be set.
    private static bool CaseSensitive(string root)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var fsutil = Process.Start(new ProcessStartInfo("fsutil.exe", ["file", "setCaseSensitiveInfo", root, "enable"])
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                });
                fsutil?.WaitForExit();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        Directory.CreateDirectory(Path.Combine(root, "probe"));
        var sensitive = !Directory.Exists(Path.Combine(root, "PROBE"));
        Directory.Delete(Path.Combine(root, "probe"));
        return sensitive;
    }
}
