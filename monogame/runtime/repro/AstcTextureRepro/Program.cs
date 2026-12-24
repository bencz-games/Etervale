using EtervaleGpuRepro;
using Microsoft.Xna.Framework;

using var game = new ProbeGame();
game.Run();
return game.Result;

sealed class ProbeGame : Game
{
    public int Result { get; private set; } = 1;

    public ProbeGame()
    {
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = Microsoft.Xna.Framework.Graphics.GraphicsProfile.HiDef };
    }

    protected override void Draw(GameTime gameTime)
    {
        try
        {
            Result = AstcTextureProbe.Run(GraphicsDevice, Console.WriteLine) ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ASTC-PROBE] FAIL {ex}");
        }
        Exit();
    }
}
