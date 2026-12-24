using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// Verification of issue 016 of Etervale's MonoGame fork (monogame/issues/016-depth-surface-targets.md): an 8 × 4
// SurfaceFormat.Depth32Float render target, drawn into by passes without colour, read back through a pixel shader into a
// Vector4 target and compared exactly.
//  1. A full triangle at depth 0.75, then one at 0.25 whose left half is cut by clip: Load reads 0.75 left, 0.25 right.
//  2. The same surface through GatherRed with a point sampler.
//  3. Bound again in a later pass without a clear: a triangle at 0.5 tested against the kept depth changes only the
//     left half (the surface keeps its content between passes, and its depth is tested).
//  4. A clear that names the target and the depth buffer sets every texel to the clear depth (no colour to clear).
//  5. Rectangle clears (issue 028) over a surface at 0.25, with a one-column viewport: columns 2-4 to 0.5, a rectangle
//     reaching past the surface clipped to columns 6-7 at 1.0, one wholly outside it changing nothing.
//  6. Rectangle clears of a Single colour target with a 24-bit depth buffer, drawn at colour 0.25 and depth 0.5:
//     columns 2-4 cleared to colour 1 and depth 1, columns 6-7 to depth 1 only; a draw at colour 0.75 and depth 0.75
//     over the right half then passes the depth test only where the depth was cleared.
// Exit code: the number of failed checks (0 = pass).
using var game = new DepthSurfaceRepro.ReproGame();
game.Run();
return game.Failures;

namespace DepthSurfaceRepro
{
    internal sealed class ReproGame : Game
    {
        private const int Width = 8, Height = 4;
        private Effect? _effect;
        private VertexBuffer? _triangle;
        private RenderTarget2D? _surface;
        private RenderTarget2D? _readback;
        private RenderTarget2D? _atlas;

        public int Failures { get; private set; }

        public ReproGame()
        {
            _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 };
            Content.RootDirectory = "Content";
        }

        protected override void LoadContent()
        {
            _effect = Content.Load<Effect>("Depth");
            _triangle = new VertexBuffer(GraphicsDevice, VertexPositionTexture.VertexDeclaration, 3, BufferUsage.WriteOnly);
            _triangle.SetData(new VertexPositionTexture[]
            {
                new(new Vector3(-1, 1, 0), new Vector2(0, 0)),
                new(new Vector3(3, 1, 0), new Vector2(2, 0)),
                new(new Vector3(-1, -3, 0), new Vector2(0, 2)),
            });
            _surface = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Depth32Float, DepthFormat.None, 0,
                RenderTargetUsage.PreserveContents);
            _readback = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Vector4, DepthFormat.None);
            _atlas = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Single, DepthFormat.Depth24, 0,
                RenderTargetUsage.PreserveContents);
        }

        private void DrawDepth(float depth, bool clipLeft, string technique = "Depth", float colour = 0)
        {
            GraphicsDevice.BlendState = BlendState.Opaque;
            GraphicsDevice.DepthStencilState = DepthStencilState.Default;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            _effect!.Parameters["Params"].SetValue(new Vector4(depth, clipLeft ? 1 : 0, colour, 0));
            Draw(technique);
        }

        private void Draw(string technique)
        {
            GraphicsDevice.SetVertexBuffer(_triangle);
            _effect!.CurrentTechnique = _effect.Techniques[technique];
            _effect.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, 1);
        }

        private void Check(string name, string technique, Func<int, float> expectedAtColumn, RenderTarget2D? source = null)
        {
            GraphicsDevice.SetRenderTarget(_readback);
            GraphicsDevice.Clear(new Color(0, 0, 0, 0));
            GraphicsDevice.BlendState = BlendState.Opaque;
            GraphicsDevice.DepthStencilState = DepthStencilState.None;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            _effect!.Parameters["Surface"].SetValue(source ?? _surface);
            _effect.Parameters["Params"].SetValue(Vector4.Zero);
            Draw(technique);
            GraphicsDevice.SetRenderTarget(null);
            var read = new Vector4[Width * Height];
            _readback!.GetData(read);
            int wrong = 0;
            for (int i = 0; i < read.Length; i++)
            {
                if (read[i].X != expectedAtColumn(i % Width))
                    wrong++;
            }
            Report(name, wrong == 0, $"{wrong} of {read.Length} texels wrong (first row {string.Join(' ', read.Take(Width).Select(v => v.X))})");
        }

        private void Report(string name, bool passed, string detail)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}: {detail}");
            if (!passed)
                Failures++;
        }

        private void CheckMultisampleTargets()
        {
            var device = GraphicsDevice;
            using var effect = new BasicEffect(device) { VertexColorEnabled = true, World = Matrix.Identity, View = Matrix.Identity, Projection = Matrix.Identity };
            using var rasterizer = new RasterizerState { CullMode = CullMode.None, MultiSampleAntiAlias = true };
            var vertices = new VertexPositionColor[]
            {
                new(new Vector3(-1, 1, 0.5f), Color.Red),
                new(new Vector3(3, 1, 0.5f), Color.Red),
                new(new Vector3(-1, -3, 0.5f), Color.Red),
            };
            foreach (var requested in new[] { 0, 2, 4 })
            {
                int selected = device.GetSupportedRenderTarget2DMultiSampleCount(SurfaceFormat.HalfVector4, DepthFormat.Depth32Float, requested);
                bool valid = (selected == 0 || selected == 2 || selected == 4) && selected <= requested;
                if (!valid)
                {
                    Report($"MSAA {requested}", false, $"invalid negotiated count {selected}");
                    continue;
                }

                using var target = new RenderTarget2D(device, Width, Height, false, SurfaceFormat.HalfVector4, DepthFormat.Depth32Float,
                    selected, RenderTargetUsage.PreserveContents);
                device.SetRenderTarget(target);
                device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
                device.BlendState = BlendState.Opaque;
                device.DepthStencilState = DepthStencilState.Default;
                device.RasterizerState = rasterizer;
                effect.CurrentTechnique.Passes[0].Apply();
                device.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, 1);
                device.SetRenderTarget(null);
                var pixels = new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4[Width * Height];
                target.GetData(pixels);
                var pixel = pixels[Width + 1].ToVector4();
                bool red = Math.Abs(pixel.X - 1f) < 0.01f && Math.Abs(pixel.Y) < 0.01f && Math.Abs(pixel.Z) < 0.01f;
                Report($"MSAA {requested}", target.MultiSampleCount == selected && red,
                    $"selected {selected}, target {target.MultiSampleCount}, pixel {pixel}");
            }
            device.RasterizerState = RasterizerState.CullNone;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference CreateUnownedTexture(GraphicsDevice device)
        {
            var texture = new Texture2D(device, Width, Height);
            return new WeakReference(texture, trackResurrection: true);
        }

        private void CheckDeferredFinalization()
        {
            var device = GraphicsDevice;
            var reference = CreateUnownedTexture(device);
            GC.Collect();
            GC.WaitForPendingFinalizers();

            // The queue must keep the object alive, and must not have disposed it on the GC thread.
            var texture = reference.Target as Texture2D;
            if (texture is null || texture.IsDisposed)
            {
                Report("deferred finalization", false, "texture was not retained pending graphics-thread disposal");
                return;
            }

            device.SetRenderTarget(null);
            device.Clear(Color.Black);
            device.Present();
            Report("deferred finalization", texture.IsDisposed, "orphan disposed after Present");

            using var explicitTexture = new Texture2D(device, Width, Height);
            explicitTexture.Dispose();
            Report("explicit disposal", explicitTexture.IsDisposed, "explicit disposal remains synchronous");
        }

        protected override void Draw(GameTime gameTime)
        {
            GraphicsDevice.SetRenderTarget(_surface);
            GraphicsDevice.Clear(ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
            DrawDepth(0.75f, clipLeft: false);
            DrawDepth(0.25f, clipLeft: true);
            Check("depth written, clip honoured, Load", "Load", x => x < Width / 2 ? 0.75f : 0.25f);
            Check("GatherRed", "Gather", x => x < Width / 2 ? 0.75f : 0.25f);

            GraphicsDevice.SetRenderTarget(_surface);
            DrawDepth(0.5f, clipLeft: false);
            Check("content kept between passes and depth-tested", "Load", x => x < Width / 2 ? 0.5f : 0.25f);

            GraphicsDevice.SetRenderTarget(_surface);
            GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
            Check("clear of target and depth", "Load", _ => 1f);

            GraphicsDevice.SetRenderTarget(_surface);
            DrawDepth(0.25f, clipLeft: false);
            GraphicsDevice.Viewport = new Viewport(0, 0, 1, Height);
            GraphicsDevice.Clear(new Rectangle(2, 0, 3, Height), ClearOptions.DepthBuffer, Vector4.Zero, 0.5f, 0);
            GraphicsDevice.Clear(new Rectangle(6, -3, 9, 9), ClearOptions.Target | ClearOptions.DepthBuffer, Vector4.Zero, 1f, 0);
            GraphicsDevice.Clear(new Rectangle(Width, 0, 4, Height), ClearOptions.DepthBuffer, Vector4.Zero, 0f, 0);
            Check("rectangle clears clipped to the surface, viewport ignored", "Load", x => x is >= 2 and <= 4 ? 0.5f : x >= 6 ? 1f : 0.25f);

            GraphicsDevice.SetRenderTarget(_atlas);
            GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
            DrawDepth(0.5f, clipLeft: false, "Colour", 0.25f);
            GraphicsDevice.Clear(new Rectangle(2, 0, 3, Height), ClearOptions.Target | ClearOptions.DepthBuffer, Vector4.One, 1f, 0);
            GraphicsDevice.Clear(new Rectangle(6, 0, 2, Height), ClearOptions.DepthBuffer, Vector4.One, 1f, 0);
            DrawDepth(0.75f, clipLeft: true, "Colour", 0.75f);
            Check("rectangle clears of colour and 24-bit depth", "Load", x => x switch { 2 or 3 => 1f, 4 or 6 or 7 => 0.75f, _ => 0.25f }, _atlas);

            CheckMultisampleTargets();
            CheckDeferredFinalization();
            Console.WriteLine($"{Failures} failed checks");
            Exit();
            base.Draw(gameTime);
        }
    }
}
