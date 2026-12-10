using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PristonTale.Engine3D.Formats;
using PristonTale.Engine3D.IO;
using PristonTale.Engine3D.Physics;
using PristonTale.Engine3D.Rendering;
using PristonTale.Simulation.World;
using PristonTale.Simulation.World.Fields;
using PristonTale.Assets;

namespace PristonTale.Tests;

// How sharp the temporal anti-aliasing keeps the scene while the camera follows a moving character. Ricarten at noon,
// the camera at the game's distance and pitch behind a focus that moves forward at a fixed speed for two seconds of
// 60 Hz frames (a fresh history at the start), then the last frame is captured; every shot ends at the same pose, and
// the still shot (speed 0) is the converged reference. Prints each frame's high-frequency energy below the horizon (the
// mean absolute difference of the luminance from its 3x3 average) and its share of the still frame's.
internal sealed class MotionCaptureProbe : Game
{
    private sealed record Shot(string Name, float Speed);

    private static readonly Shot[] Shots = [new("still", 0f), new("walk", 70f), new("run", 140f), new("fast", 280f)];

    private const int Width = 1920;
    private const int Height = 1080;
    private const float Step = 1f / 60f;
    private const int Frames = 120;
    private const float Distance = 420f;
    private const float Pitch = 0.35f;
    private const float Heading = 1.2f;

    private readonly string _assetRoot;
    private readonly string _output;
    private readonly PresentationSettings _presentation = new();
    private PristonRenderer _renderer = null!;
    private PristonSkyLibrary _sky = null!;
    private PristonCamera _camera = null!;
    private PristonCollisionWorld _collision = null!;
    private RenderTarget2D _target = null!;
    private readonly Color[] _pixels = new Color[Width * Height];
    private Vector3 _focus;
    private int _shot;
    private int _frame;
    private double _seconds;
    private double _stillEnergy;

    public MotionCaptureProbe(string assetRoot, string contentRoot, string output)
    {
        _assetRoot = assetRoot;
        _output = output;
        _ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = Width,
            PreferredBackBufferHeight = Height,
            GraphicsProfile = GraphicsProfile.HiDef,
            SynchronizeWithVerticalRetrace = false
        };
        Content = new AbsoluteContentManager(Services, contentRoot);
        IsFixedTimeStep = false;
    }

    protected override void LoadContent()
    {
        Directory.CreateDirectory(_output);
        var field = new WorldCatalog().AllFields.Single(candidate => candidate.FieldCode == FieldCodes.Ricarten);
        _sky = PristonSkyLibrary.LoadBootstrap(GraphicsDevice, _assetRoot);
        _renderer = new PristonRenderer(GraphicsDevice, Content, presentation: _presentation) { Sky = _sky, DayLengthSeconds = 0, FieldSky = true };
        _renderer.SkyProfiles = new PristonSkyProfiles(PristonSkyProfiles.Resolve(field.Backdrop.Day),
            PristonSkyProfiles.Resolve(field.Backdrop.Glow), PristonSkyProfiles.Resolve(field.Backdrop.Night));
        var reader = new PristonSmdReader();
        var stage = reader.ReadStage(Resolve(field.StageSmd));
        var models = field.StageObjectSmds.Select(path => reader.ReadModel(Resolve(path))).ToArray();
        _renderer.PrepareStageTexturesAsync(stage, models).GetAwaiter().GetResult();
        _renderer.AddStage(stage, models);
        _collision = new PristonCollisionWorld(stage);
        var start = field.StartPoints[0];
        _focus = _collision.TryGetFloorHeight(new Vector3(start.X, 5000f, -start.Z), out var height)
            ? new Vector3(start.X, height, -start.Z)
            : new Vector3(start.X, 0f, -start.Z);
        _target = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
        _presentation.ApplyRendering(new ClientSettings());
        _renderer.SetTimeOfDay(12f);
    }

    protected override void Update(GameTime gameTime)
    {
        if (_shot >= Shots.Length)
        {
            Exit();
            return;
        }

        _seconds += Step;
        _renderer.Update(new GameTime(TimeSpan.FromSeconds(_seconds), TimeSpan.FromSeconds(Step)));
    }

    protected override void Draw(GameTime gameTime)
    {
        if (_shot >= Shots.Length)
        {
            return;
        }

        var shot = Shots[_shot];
        if (_frame == 0)
        {
            _renderer.ResetTemporalState();
        }

        // The focus reaches the end pose on the last frame.
        var forward = new Vector3(MathF.Sin(Heading), 0f, MathF.Cos(Heading));
        var focus = _focus - forward * (shot.Speed * Step * (Frames - 1 - _frame));
        var eye = focus - forward * (Distance * MathF.Cos(Pitch)) + Vector3.Up * (Distance * MathF.Sin(Pitch));
        GraphicsDevice.SetRenderTarget(_target);
        _camera ??= new PristonCamera(eye, forward);
        _camera.SetScriptedView(GraphicsDevice, eye, focus + Vector3.Up * 30f);
        _renderer.Draw(_camera);
        _renderer.ComposeScene();
        GraphicsDevice.SetRenderTarget(null);
        if (++_frame < Frames)
        {
            return;
        }

        _target.GetData(_pixels);
        var energy = Energy(_pixels);
        if (shot.Speed == 0f)
        {
            _stillEnergy = energy;
        }

        for (var index = 0; index < _pixels.Length; index++)
        {
            _pixels[index].A = 255;
        }

        using (var opaque = new Texture2D(GraphicsDevice, Width, Height))
        {
            opaque.SetData(_pixels);
            using var stream = File.Create(Path.Combine(_output, $"{shot.Name}.png"));
            opaque.SaveAsPng(stream, Width, Height);
        }

        Console.WriteLine(FormattableString.Invariant(
            $"Motion {shot.Name} ({shot.Speed:0} units/s): high-frequency energy {energy:F3}, {energy / _stillEnergy * 100.0:F1} % of the still frame"));
        _frame = 0;
        _shot++;
    }

    // The mean absolute difference of the luminance from its 3x3 average over the lower two thirds of the frame.
    private static double Energy(Color[] pixels)
    {
        static double Luma(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
        var sum = 0.0;
        var count = 0;
        for (var y = Height / 3; y < Height - 1; y++)
        {
            for (var x = 1; x < Width - 1; x++)
            {
                var average = 0.0;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        average += Luma(pixels[(y + dy) * Width + x + dx]);
                    }
                }

                sum += Math.Abs(Luma(pixels[y * Width + x]) - average / 9.0);
                count++;
            }
        }

        return sum / count;
    }

    protected override void UnloadContent()
    {
        _target.Dispose();
        _sky.Dispose();
    }

    private string Resolve(string relative) => AssetFiles.Resolve(Path.Combine(_assetRoot, relative.Replace('\\', '/')));
}
