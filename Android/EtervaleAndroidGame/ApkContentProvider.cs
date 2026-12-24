using Android.Content.Res;
using MonoGame.Framework.Content;

namespace EtervaleAndroidGame;

internal sealed class ApkContentProvider(AssetManager assets) : IContentProvider
{
    public Task<bool> FetchContent(string relativePath) => Task.FromResult(true);

    public Stream OpenReadStream(string relativePath)
    {
        var name = relativePath.Replace('\\', '/');
        if (Path.IsPathRooted(name) || !name.StartsWith("Content/", StringComparison.Ordinal)
            || name.Split('/').Any(part => part is ".." or "." or ""))
        {
            throw new FileNotFoundException("Invalid packaged content path", relativePath);
        }

        using var source = assets.Open(name);
        // ContentReader seeks within XNB data, whereas APK asset streams need not be seekable.
        var buffer = new MemoryStream();
        try
        {
            source.CopyTo(buffer);
            buffer.Position = 0;
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }
}
