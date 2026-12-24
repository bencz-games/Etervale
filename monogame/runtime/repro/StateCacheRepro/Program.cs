using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// Repro of the state-cache defects of MonoGame's Vulkan runtime (monogame/upstream/06-state-caches.md).
//  1. Collision: two everyday blend states whose MGG_BlendState_Info bytes have the same 32-bit FNV-1a hash. The
//     runtime's hash-only cache returns the first state for the second, so the second draws with the wrong blending.
//  2. Stress: thousands of frames, each with a fresh random blend state (and depth-stencil and rasterizer states),
//     disposed while still current, so the runtime frees states that the device still points at and allocates new ones
//     at the same addresses. Every frame's pixels are checked against the blend equation on the CPU.
//  3. Viewport (change 8): a target filled one row at a time, each row drawn with a full-screen quad inside a viewport
//     chosen after SetRenderTarget. The runtime reset the viewport to the full target at the lazily begun render pass, so
//     the last row's colour covered the whole target.
//  4. Uniform buffer (change 9): 80 000 draws with fresh constants before one Present, more than the frame's 32 MB
//     uniform buffer holds; the last draw's colour must be in the target.
//  5. Pixel-shader constants (change 11): two draws that differ only in a constant of the pixel shader (Content/
//     PixelConstants.fx, whose vertex shader reads none). The runtime ignored the change and the second draw used the
//     first draw's constants.
// Exit code: the number of failed checks (0 = pass).
using var game = new StateCacheRepro.ReproGame(args.Length > 0 ? int.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture) : 2000);
game.Run();
return game.Failures;

namespace StateCacheRepro
{
    internal sealed class ReproGame : Game
    {
        private const int Size = 4;
        private readonly int _frames;
        private readonly GraphicsDeviceManager _graphics;
        private readonly Random _random = new(20261013);
        private RenderTarget2D? _target;
        private RenderTarget2D? _other;
        private BasicEffect? _effect;
        private SpriteBatch? _samplerBatch;
        private Texture2D? _samplerPixel;
        private bool _samplerDrawn;
        private RenderTarget2D? _retirementOutput;
        private bool _retirementDrawn;
        private bool _shaderRetirementPending;
        private int _frame;

        public int Failures { get; private set; }

        public ReproGame(int frames)
        {
            _frames = frames;
            _graphics = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 };
            Content.RootDirectory = "Content";
        }

        protected override void LoadContent()
        {
            // PreserveContents: MonoGame clears a DiscardContents target whenever it is bound (the banded test rebinds it).
            _target = new RenderTarget2D(GraphicsDevice, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
            _other = new RenderTarget2D(GraphicsDevice, Size, Size, false, SurfaceFormat.Color, DepthFormat.None);
            _retirementOutput = new RenderTarget2D(GraphicsDevice, Size, Size, false,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            _samplerBatch = new SpriteBatch(GraphicsDevice);
            _samplerPixel = new Texture2D(GraphicsDevice, 1, 1);
            _samplerPixel.SetData(new[] { Color.White });
            _effect = new BasicEffect(GraphicsDevice) { VertexColorEnabled = true, World = Matrix.Identity, View = Matrix.Identity, Projection = Matrix.Identity };
        }

        protected override void Draw(GameTime gameTime)
        {
            CheckShaderRetirementPixel();
            // Exercise recreation while the ordinary stress test continues drawing and checking pixels.
            if (_frame > 0 && _frame <= Math.Min(_frames, 8))
            {
                _graphics.PreferredBackBufferWidth = _frame % 2 == 0 ? 64 : 160;
                _graphics.PreferredBackBufferHeight = _frame % 2 == 0 ? 64 : 120;
                _graphics.ApplyChanges();
                Console.WriteLine($"resize request {_frame}: {_graphics.PreferredBackBufferWidth}x{_graphics.PreferredBackBufferHeight}");
            }

            if (_frame == 0)
            {
                CollisionTest();
                ViewportTest();
                BorderSamplerTest();
                PixelConstantsTest();
            }
            else if (_frame <= _frames)
            {
                StressStep();
                SamplerRetirementStep();
                TextureRetirementStep();
            }
            else
            {
                // Last: the 80 000 user-primitive draws leave as many dynamic vertex buffers in the runtime's free list,
                // which slows every later frame down.
                CheckSamplerPixel();
                CheckRetiredTexturePixel();
                UniformOverflowTest();
                Console.WriteLine($"{_frames} stress frames, {Failures} failed checks");
                Exit();
            }
            _frame++;
            GraphicsDevice.SetRenderTarget(null);
            GraphicsDevice.Clear(Color.Black);
            base.Draw(gameTime);
        }

        // DestinationColor/Zero (alpha One/Zero, RGB) and Zero/InverseSourceAlpha (alpha BlendFactor/SourceAlpha, RGB):
        // MG_ComputeHash 0x880212a5 for both.
        private void CollisionTest()
        {
            var multiply = new BlendState
            {
                ColorSourceBlend = Blend.DestinationColor, ColorDestinationBlend = Blend.Zero,
                AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.Zero,
                ColorWriteChannels = ColorWriteChannels.Red | ColorWriteChannels.Green | ColorWriteChannels.Blue,
            };
            var fade = new BlendState
            {
                ColorSourceBlend = Blend.Zero, ColorDestinationBlend = Blend.InverseSourceAlpha,
                AlphaSourceBlend = Blend.BlendFactor, AlphaDestinationBlend = Blend.SourceAlpha,
                ColorWriteChannels = ColorWriteChannels.Red | ColorWriteChannels.Green | ColorWriteChannels.Blue,
            };
            var dst = new Color(200, 150, 100, 255);
            var src = new Color(128, 64, 32, 64);
            Check("collision: multiply", multiply, src, dst, Color.White);
            Check("collision: fade (same hash)", fade, src, dst, Color.White);
        }

        private void ViewportTest()
        {
            var device = GraphicsDevice;
            var colours = new[] { Color.Red, Color.Lime, Color.Blue, Color.Yellow };
            device.SetRenderTarget(_target);
            device.Clear(Color.Black);
            device.BlendState = BlendState.Opaque;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            for (int row = 0; row < Size; row++)
            {
                // As a banded map does, one band per frame: other targets in between, then bind it and choose the band.
                device.SetRenderTarget(_other);
                DrawQuad(Color.Gray, Color.White);
                device.SetRenderTarget(_target);
                device.Viewport = new Viewport(0, row, Size, 1);
                DrawQuad(colours[row], Color.White);
            }
            device.SetRenderTarget(null);
            var pixels = new Color[Size * Size];
            _target!.GetData(pixels);
            for (int row = 0; row < Size; row++)
            {
                if (pixels[row * Size + 1] != colours[row])
                {
                    Failures++;
                    Console.WriteLine($"viewport: row {row} expected {colours[row]}, got {pixels[row * Size + 1]}");
                }
            }
        }

        private void PixelConstantsTest()
        {
            var device = GraphicsDevice;
            // Effect clones do not own shader modules; retire the actual cached source, not just its clone.
            var field = typeof(GraphicsDevice).GetField("EffectCache",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var cache = field?.GetValue(device) as Dictionary<int, Effect>
                ?? throw new InvalidOperationException("Cannot locate the effect source cache for retirement repro.");
            var priorKeys = cache.Keys.ToHashSet();
            var effect = Content.Load<Effect>("PixelConstants");
            var added = cache.Keys.Where(key => !priorKeys.Contains(key)).ToArray();
            if (added.Length != 1)
                throw new InvalidOperationException("Expected exactly one new shader-owning effect source.");
            var colour = effect.Parameters["Colour"];
            device.SetRenderTarget(_target);
            device.Clear(Color.Black);
            device.BlendState = BlendState.Opaque;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            var quad = new[]
            {
                new VertexPositionColor(new Vector3(-1, -1, 0), Color.White), new VertexPositionColor(new Vector3(-1, 1, 0), Color.White),
                new VertexPositionColor(new Vector3(1, -1, 0), Color.White), new VertexPositionColor(new Vector3(1, 1, 0), Color.White),
            };
            // Same vertices, textures and states; only the pixel shader's constant changes between the two draws.
            foreach (var c in new[] { Color.Red, Color.Lime })
            {
                colour.SetValue(c.ToVector4());
                effect.CurrentTechnique.Passes[0].Apply();
                device.DrawUserPrimitives(PrimitiveType.TriangleStrip, quad, 0, 2);
            }
            device.SetRenderTarget(null);
            var pixels = new Color[Size * Size];
            _target!.GetData(pixels);
            if (pixels[Size + 1] != Color.Lime)
            {
                Failures++;
                Console.WriteLine($"pixel constants: expected the second draw's {Color.Lime}, got {pixels[Size + 1]}");
            }

            // This draw is not read back until after Present. Retiring the actual shader owner here must not
            // destroy its descriptor pool or pipeline while the recorded draw still needs them.
            device.SetRenderTarget(_target);
            device.Clear(Color.Black);
            colour.SetValue(Color.Blue.ToVector4());
            effect.CurrentTechnique.Passes[0].Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleStrip, quad, 0, 2);
            device.SetRenderTarget(null);
            var owner = cache[added[0]];
            cache.Remove(added[0]);
            effect.Dispose();
            owner.Dispose();
            _shaderRetirementPending = true;
        }

        private void CheckShaderRetirementPixel()
        {
            if (!_shaderRetirementPending)
                return;
            var pixels = new Color[Size * Size];
            _target!.GetData(pixels);
            if (pixels[Size + 1] != Color.Blue)
            {
                Failures++;
                Console.WriteLine($"shader retirement: expected {Color.Blue}, got {pixels[Size + 1]}");
            }
            else
                Console.WriteLine("PASS shader retirement before Present");
            _shaderRetirementPending = false;
        }

        private void BorderSamplerTest()
        {
            var device = GraphicsDevice;
            using var texture = new Texture2D(device, 1, 1);
            texture.SetData(new[] { Color.Lime });
            using var batch = new SpriteBatch(device);

            var colours = new[]
            {
                Color.Transparent,
                Color.Black,
                Color.White,
                new Color(64, 128, 192, 255)
            };

            foreach (var colour in colours)
            {
                using var sampler = new SamplerState
                {
                    Filter = TextureFilter.Point,
                    AddressU = TextureAddressMode.Border,
                    AddressV = TextureAddressMode.Border,
                    BorderColor = colour
                };

                device.SetRenderTarget(_target);
                device.Clear(Color.Magenta);

                batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, sampler,
                    DepthStencilState.None, RasterizerState.CullNone);
                batch.Draw(texture, new Rectangle(0, 0, Size, Size),
                    new Rectangle(-2, -2, 1, 1), Color.White);
                batch.End();

                device.SetRenderTarget(null);

                var pixels = new Color[Size * Size];
                _target!.GetData(pixels);
                var actual = pixels[Size + 1];

                bool custom = colour == colours[^1];
                bool fallback = custom && actual == Color.Transparent;
                bool passed = actual == colour || fallback;

                Console.WriteLine(
                    $"border sampler: requested {colour}, got {actual}, " +
                    $"{(passed ? "PASS" : "FAIL")}" +
                    $"{(fallback ? " (custom fallback)" : "")}");

                if (!passed)
                {
                    Failures++;
                }

                device.SamplerStates[0] = SamplerState.PointClamp;
            }
        }

        private void UniformOverflowTest()
        {
            var device = GraphicsDevice;
            device.SetRenderTarget(_target);
            device.BlendState = BlendState.Opaque;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            const int draws = 80_000;
            int last = 0;
            for (int i = 0; i < draws; i++)
            {
                last = i % 251;
                DrawQuad(Color.White, new Color(last, 255 - last, 128, 255));
            }
            device.SetRenderTarget(null);
            var pixels = new Color[Size * Size];
            _target!.GetData(pixels);
            var expected = new Color(last, 255 - last, 128, 255);
            var got = pixels[Size + 1];
            if (Math.Abs(got.R - expected.R) > 1 || Math.Abs(got.G - expected.G) > 1 || Math.Abs(got.B - expected.B) > 1)
            {
                Failures++;
                Console.WriteLine($"uniform buffer: {draws} draws in one frame, expected {expected}, got {got}");
            }
            _effect!.DiffuseColor = Vector3.One;
        }

        // A full-target quad in the vertex colour times the effect's diffuse colour (fresh constants when it changes).
        private void DrawQuad(Color vertex, Color diffuse)
        {
            _effect!.DiffuseColor = diffuse.ToVector3();
            var quad = new[]
            {
                new VertexPositionColor(new Vector3(-1, -1, 0), vertex), new VertexPositionColor(new Vector3(-1, 1, 0), vertex),
                new VertexPositionColor(new Vector3(1, -1, 0), vertex), new VertexPositionColor(new Vector3(1, 1, 0), vertex),
            };
            _effect.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleStrip, quad, 0, 2);
        }

        private void SamplerRetirementStep()
        {
            CheckSamplerPixel();

            var device = GraphicsDevice;
            device.SetRenderTarget(_other);
            device.Clear(Color.Black);

            using (var sampler = new SamplerState
            {
                Filter = TextureFilter.Point,
                AddressU = TextureAddressMode.Clamp,
                AddressV = TextureAddressMode.Clamp
            })
            {
                _samplerBatch!.Begin(SpriteSortMode.Deferred, BlendState.Opaque, sampler);
                _samplerBatch.Draw(_samplerPixel!, new Rectangle(0, 0, Size / 2, Size), Color.Lime);
                _samplerBatch.End();

                // Dispose while this sampler is still bound.
            }

            if (!ReferenceEquals(device.SamplerStates[0], SamplerState.LinearWrap))
            {
                Failures++;
                Console.WriteLine("FAIL disposed sampler binding was not replaced");
            }

            // Draw again in the same frame using the replacement.
            _samplerBatch!.Begin(SpriteSortMode.Deferred, BlendState.Opaque, device.SamplerStates[0]);
            _samplerBatch.Draw(_samplerPixel!, new Rectangle(Size / 2, 0, Size / 2, Size), Color.Cyan);
            _samplerBatch.End();

            device.SetRenderTarget(null);
            _samplerDrawn = true;
        }

        private void CheckSamplerPixel()
        {
            if (!_samplerDrawn)
                return;

            var pixels = new Color[Size * Size];
            _other!.GetData(pixels);

            if (pixels[Size + 1] != Color.Lime || pixels[Size + 3] != Color.Cyan)
            {
                Failures++;
                Console.WriteLine($"FAIL sampler retirement: {pixels[Size + 1]}, {pixels[Size + 3]}");
            }

            _samplerDrawn = false;
        }

        // Record a draw into a depth-backed target, sample it in another pass, then retire it before Present.
        // The next frame verifies the output of those recorded commands.
        private void TextureRetirementStep()
        {
            CheckRetiredTexturePixel();
            var device = GraphicsDevice;
            using var target = new RenderTarget2D(device, Size, Size, false, SurfaceFormat.Color,
                DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
            device.SetRenderTarget(target);
            device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Black, 1f, 0);
            _samplerBatch!.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                DepthStencilState.Default);
            _samplerBatch.Draw(_samplerPixel!, new Rectangle(0, 0, Size, Size), Color.Red);
            _samplerBatch.End();
            device.SetRenderTarget(_retirementOutput);
            device.Clear(Color.Black);
            _samplerBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp);
            _samplerBatch.Draw(target, new Rectangle(0, 0, Size, Size), Color.White);
            _samplerBatch.End();
            device.SetRenderTarget(null);
            device.Textures[0] = null;
            _retirementDrawn = true;
        }

        private void CheckRetiredTexturePixel()
        {
            if (!_retirementDrawn)
                return;
            var pixels = new Color[Size * Size];
            _retirementOutput!.GetData(pixels);
            if (pixels[Size + 1] != Color.Red)
            {
                Failures++;
                Console.WriteLine($"texture retirement: expected {Color.Red}, got {pixels[Size + 1]}");
            }
            _retirementDrawn = false;
        }

        private void StressStep()
        {
            var functions = new[] { BlendFunction.Add, BlendFunction.Subtract, BlendFunction.ReverseSubtract, BlendFunction.Min, BlendFunction.Max };
            var state = new BlendState
            {
                ColorSourceBlend = (Blend)_random.Next(13), ColorDestinationBlend = (Blend)_random.Next(13),
                ColorBlendFunction = functions[_random.Next(5)],
                AlphaSourceBlend = (Blend)_random.Next(13), AlphaDestinationBlend = (Blend)_random.Next(13),
                AlphaBlendFunction = functions[_random.Next(5)],
                ColorWriteChannels = (ColorWriteChannels)(1 + _random.Next(15)),
            };
            // Fresh depth-stencil and rasterizer states too (the same caches and destroy queues).
            using var depth = new DepthStencilState { DepthBufferEnable = false, StencilEnable = _random.Next(2) == 0, ReferenceStencil = _random.Next(256) };
            using var raster = new RasterizerState { CullMode = CullMode.None, DepthBias = _random.Next(100) * 1e-6f };
            GraphicsDevice.DepthStencilState = depth;
            GraphicsDevice.RasterizerState = raster;
            var src = new Color(_random.Next(256), _random.Next(256), _random.Next(256), _random.Next(256));
            var dst = new Color(_random.Next(256), _random.Next(256), _random.Next(256), _random.Next(256));
            var factor = new Color(_random.Next(256), _random.Next(256), _random.Next(256), _random.Next(256));
            Check($"stress {_frame}", state, src, dst, factor);
            // Disposed while still the device's current state (released natively, destroyed a few frames later, while
            // the device may still point at it).
            state.Dispose();
            GraphicsDevice.DepthStencilState = DepthStencilState.None;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        }

        private void Check(string name, BlendState state, Color src, Color dst, Color factor)
        {
            var device = GraphicsDevice;
            device.SetRenderTarget(_target);
            device.Clear(dst);
            device.BlendState = state;
            device.BlendFactor = factor;
            if (device.DepthStencilState.DepthBufferEnable)
                device.DepthStencilState = DepthStencilState.None;
            var quad = new[]
            {
                new VertexPositionColor(new Vector3(-1, -1, 0), src), new VertexPositionColor(new Vector3(-1, 1, 0), src),
                new VertexPositionColor(new Vector3(1, -1, 0), src), new VertexPositionColor(new Vector3(1, 1, 0), src),
            };
            _effect!.CurrentTechnique.Passes[0].Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleStrip, quad, 0, 2);
            device.SetRenderTarget(null);

            var pixels = new Color[Size * Size];
            _target!.GetData(pixels);
            var expected = BlendEquation(state, src.ToVector4(), dst.ToVector4(), factor.ToVector4());
            var got = pixels[Size + 1].ToVector4();
            float error = Vector4.Distance(expected, got) * 255f;
            if (error > 3f)
            {
                Failures++;
                if (Failures <= 20)
                    Console.WriteLine($"{name}: expected {Format(expected)}, got {Format(got)} ({Describe(state)})");
            }
        }

        private static string Format(Vector4 c) => $"({c.X * 255:F0}, {c.Y * 255:F0}, {c.Z * 255:F0}, {c.W * 255:F0})";

        private static string Describe(BlendState s) =>
            $"{s.ColorSourceBlend}/{s.ColorDestinationBlend} {s.ColorBlendFunction}, a {s.AlphaSourceBlend}/{s.AlphaDestinationBlend} {s.AlphaBlendFunction}, write {s.ColorWriteChannels}";

        // The blend equation (D3D/Vulkan semantics) on 8-bit UNORM values.
        private static Vector4 BlendEquation(BlendState s, Vector4 src, Vector4 dst, Vector4 f)
        {
            Vector4 Factor(Blend b, bool alpha)
            {
                float sat = Math.Min(src.W, 1f - dst.W);
                return b switch
                {
                    Blend.One => Vector4.One,
                    Blend.Zero => Vector4.Zero,
                    Blend.SourceColor => src,
                    Blend.InverseSourceColor => Vector4.One - src,
                    Blend.SourceAlpha => new Vector4(src.W),
                    Blend.InverseSourceAlpha => new Vector4(1f - src.W),
                    Blend.DestinationColor => dst,
                    Blend.InverseDestinationColor => Vector4.One - dst,
                    Blend.DestinationAlpha => new Vector4(dst.W),
                    Blend.InverseDestinationAlpha => new Vector4(1f - dst.W),
                    Blend.BlendFactor => f,
                    Blend.InverseBlendFactor => Vector4.One - f,
                    _ => alpha ? Vector4.One : new Vector4(sat),
                };
            }

            static float Op(BlendFunction op, float a, float b, float sa, float sb) => op switch
            {
                BlendFunction.Add => a * sa + b * sb,
                BlendFunction.Subtract => a * sa - b * sb,
                BlendFunction.ReverseSubtract => b * sb - a * sa,
                BlendFunction.Min => Math.Min(a, b),
                _ => Math.Max(a, b),
            };

            var cs = Factor(s.ColorSourceBlend, false);
            var cd = Factor(s.ColorDestinationBlend, false);
            var as_ = Factor(s.AlphaSourceBlend, true);
            var ad = Factor(s.AlphaDestinationBlend, true);
            var r = new Vector4(
                Op(s.ColorBlendFunction, src.X, dst.X, cs.X, cd.X),
                Op(s.ColorBlendFunction, src.Y, dst.Y, cs.Y, cd.Y),
                Op(s.ColorBlendFunction, src.Z, dst.Z, cs.Z, cd.Z),
                Op(s.AlphaBlendFunction, src.W, dst.W, as_.W, ad.W));
            r = Vector4.Clamp(r, Vector4.Zero, Vector4.One);
            var w = s.ColorWriteChannels;
            return new Vector4(
                (w & ColorWriteChannels.Red) != 0 ? r.X : dst.X,
                (w & ColorWriteChannels.Green) != 0 ? r.Y : dst.Y,
                (w & ColorWriteChannels.Blue) != 0 ? r.Z : dst.Z,
                (w & ColorWriteChannels.Alpha) != 0 ? r.W : dst.W);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _target?.Dispose();
                _other?.Dispose();
                _retirementOutput?.Dispose();
                _samplerBatch?.Dispose();
                _samplerPixel?.Dispose();
                _effect?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
