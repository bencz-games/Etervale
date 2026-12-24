using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using var game = new TransferLifetimeRepro();
game.Run();
return game.Result;

internal sealed class TransferLifetimeRepro : Game
{
    private const int Frames = 256;
    private readonly GraphicsDeviceManager _graphics;
    private readonly SemaphoreSlim _uploads = new(0, Frames);
    private readonly CancellationTokenSource _stop = new();
    private Texture2D? _texture;
    private Task? _worker;
    private int _frame;

    public int Result { get; private set; } = 1;

    public TransferLifetimeRepro()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 64,
            PreferredBackBufferHeight = 64
        };
    }

    protected override void LoadContent()
    {
        var texture = new Texture2D(GraphicsDevice, 1, 1);
        _texture = texture;
        _worker = Task.Run(() => Upload(texture));
    }

    private void Upload(Texture2D texture)
    {
        var pixel = new Color[1];
        for (int i = 0; i < Frames; i++)
        {
            _uploads.Wait(_stop.Token);
            pixel[0] = i == Frames - 1 ? Color.Lime : Color.Red;
            for (int j = 0; j < 4; j++)
            {
                texture.SetData(pixel);
            }
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        if (_frame < Frames)
        {
            _uploads.Release();
            if (_frame > 0 && _frame % 8 == 0)
            {
                int size = (_frame / 8) % 2 == 0 ? 64 : 160;
                _graphics.PreferredBackBufferWidth = size;
                _graphics.PreferredBackBufferHeight = size;
                _graphics.ApplyChanges();
            }
        }

        using (var target = new RenderTarget2D(GraphicsDevice, 4, 4, false,
            SurfaceFormat.Color, DepthFormat.None))
        {
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(Color.CornflowerBlue);
            GraphicsDevice.SetRenderTarget(null);
        }
        GraphicsDevice.Clear(Color.Black);
        _frame++;

        if (_frame >= Frames && _worker is { IsCompleted: true })
        {
            _worker.GetAwaiter().GetResult();
            var pixel = new Color[1];
            _texture!.GetData(pixel);
            Result = pixel[0] == Color.Lime ? 0 : 1;
            string status = Result == 0 ? "PASS" : "FAIL";
            Console.WriteLine($"{status} concurrent transfer and retirement: {_frame} frames, {Frames * 4} uploads");
            Exit();
        }
        base.Draw(gameTime);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stop.Cancel();
            try
            {
                _worker?.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _texture?.Dispose();
                _uploads.Dispose();
                _stop.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
