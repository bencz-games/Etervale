using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// Verification of issue 032 of Etervale's MonoGame fork (monogame/issues/032-texture-table.md): the device's texture
// table, read back exactly from an 8 × 4 Vector4 target or a storage buffer. Textures A to G are 2 × 1 HalfVector4
// textures whose two texels hold (10, 20), (30, 40), ... (130, 140); sampler slot 0 is PointClamp, slot 1 LinearClamp.
//  1. The device reports the feature and at least 1024 slots; A, B and C take slots 0, 1 and 2, and adding A again
//     gives its slot back.
//  2. Pixel stage: four draws, each a column, sample their slot with their sampler at u = 0.375: A and B with the point
//     sampler (10, 30), C and A with the linear one (52.5, 12.5).
//  3. Vertex stage, from indirect commands: command k draws column k as instance k, whose vertex shader reads the slot
//     Slots[k] (C, A, B): 50, 10, 30.
//  4. A program whose stages have no resources of their own reads slot 1 (B) over the whole target: 30.
//  5. Compute: a dispatch reads the slots C, A, B, C into a buffer: 50, 10, 30, 50.
//  6. B is removed and C disposed; D, added in the same frame, takes slot 3 and G, added in the next frame, slot 4 (the
//     freed slots wait for the frames in flight). Nine frames after the removal E and F take the freed slots 1 and 2,
//     and draws sampling slots 1, 2 and 3 read E, F and D: 90, 110, 70.
// Exit code: the number of failed checks (0 = pass).
using var game = new TextureTableRepro.ReproGame();
game.Run();
return game.Failures;

namespace TextureTableRepro
{
    internal sealed class ReproGame : Game
    {
        private const int Width = 8, Height = 4;
        private Effect? _effect;
        private VertexBuffer? _fullScreen;
        private VertexBuffer? _columns;
        private IndexBuffer? _indices;
        private RenderTarget2D? _target;
        private TextureTable? _table;
        private readonly Texture2D?[] _textures = new Texture2D?[7];
        private int _frame;
        private int _slotD = -1;

        public int Failures { get; private set; }

        public ReproGame()
        {
            _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 };
            Content.RootDirectory = "Content";
        }

        protected override void LoadContent()
        {
            _effect = Content.Load<Effect>("Table");
            _fullScreen = new VertexBuffer(GraphicsDevice, VertexPositionTexture.VertexDeclaration, 3, BufferUsage.WriteOnly);
            _fullScreen.SetData(new VertexPositionTexture[]
            {
                new(new Vector3(-1, 1, 0), Vector2.Zero),
                new(new Vector3(3, 1, 0), Vector2.Zero),
                new(new Vector3(-1, -3, 0), Vector2.Zero),
            });
            var vertices = new VertexPositionTexture[Width * 4];
            var indices = new short[Width * 6];
            for (int c = 0; c < Width; c++)
            {
                float left = -1f + c * 2f / Width, right = left + 2f / Width;
                vertices[c * 4] = new(new Vector3(left, 1, 0), Vector2.Zero);
                vertices[c * 4 + 1] = new(new Vector3(right, 1, 0), Vector2.Zero);
                vertices[c * 4 + 2] = new(new Vector3(left, -1, 0), Vector2.Zero);
                vertices[c * 4 + 3] = new(new Vector3(right, -1, 0), Vector2.Zero);
                short b = (short)(c * 4);
                indices[c * 6] = b;
                indices[c * 6 + 1] = (short)(b + 1);
                indices[c * 6 + 2] = (short)(b + 2);
                indices[c * 6 + 3] = (short)(b + 2);
                indices[c * 6 + 4] = (short)(b + 1);
                indices[c * 6 + 5] = (short)(b + 3);
            }

            _columns = new VertexBuffer(GraphicsDevice, VertexPositionTexture.VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
            _columns.SetData(vertices);
            _indices = new IndexBuffer(GraphicsDevice, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
            _indices.SetData(indices);
            _target = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Vector4, DepthFormat.None);
            for (int k = 0; k < _textures.Length; k++)
            {
                var texture = new Texture2D(GraphicsDevice, 2, 1, false, SurfaceFormat.HalfVector4);
                float first = 10 + 20 * k;
                texture.SetData(new[] { new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4(first, 0, 0, 1),
                    new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4(first + 10, 0, 0, 1) });
                _textures[k] = texture;
            }
        }

        private void Report(string name, bool passed, string detail)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}: {detail}");
            if (!passed)
                Failures++;
        }

        private void Clear()
        {
            GraphicsDevice.SetRenderTarget(_target);
            GraphicsDevice.Clear(new Color(0, 0, 0, 0));
            GraphicsDevice.BlendState = BlendState.Opaque;
            GraphicsDevice.DepthStencilState = DepthStencilState.None;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        }

        private void SampleColumn(int column, int slot, int sampler)
        {
            float left = -1f + column * 2f / Width;
            _effect!.Parameters["Slot"].SetValue(slot);
            _effect.Parameters["Sampler"].SetValue(sampler);
            _effect.Parameters["Uv"].SetValue(new Vector2(0.375f, 0.5f));
            _effect.Parameters["Column"].SetValue(new Vector4(left, left + 2f / Width, 0, 0));
            _effect.CurrentTechnique = _effect.Techniques["Sampled"];
            _effect.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.SetVertexBuffer(_fullScreen);
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, 1);
        }

        // expected: the value of each column, 0 where nothing is drawn.
        private void Check(string name, float[] expected)
        {
            GraphicsDevice.SetRenderTarget(null);
            var read = new Vector4[Width * Height];
            _target!.GetData(read);
            int wrong = 0;
            for (int i = 0; i < read.Length; i++)
            {
                if (read[i].X != expected[i % Width])
                    wrong++;
            }
            Report(name, wrong == 0, $"{wrong} of {read.Length} texels wrong (first row {string.Join(' ', read.Take(Width).Select(v => v.X))})");
        }

        protected override void Draw(GameTime gameTime)
        {
            // A frame that records nothing is not presented and does not count as a frame in flight.
            GraphicsDevice.Clear(Color.Black);
            _frame++;
            if (_frame == 1)
                FirstFrame();
            else if (_frame == 2 && _table != null)
            {
                var g = _table.Add(_textures[6]!);
                Report("slots freed a frame ago are not reused", g == 4, $"G took slot {g}");
            }
            else if (_frame == 10)
            {
                LastFrame();
                Console.WriteLine($"{Failures} failed checks");
                Exit();
            }

            base.Draw(gameTime);
        }

        private void FirstFrame()
        {
            _table = GraphicsDevice.TextureTable;
            if (_table == null)
            {
                Report("the device has a texture table", false, $"features {GraphicsDevice.Features}");
                return;
            }

            _table.SetSampler(0, SamplerState.PointClamp);
            _table.SetSampler(1, SamplerState.LinearClamp);
            int a = _table.Add(_textures[0]!), b = _table.Add(_textures[1]!), c = _table.Add(_textures[2]!);
            Report("capacity and slots in order", _table.Capacity >= 1024 && a == 0 && b == 1 && c == 2 && _table.Add(_textures[0]!) == a,
                $"capacity {_table.Capacity}, slots {a} {b} {c}");

            Clear();
            SampleColumn(0, a, 0);
            SampleColumn(1, b, 0);
            SampleColumn(2, c, 1);
            SampleColumn(3, a, 1);
            Check("pixel stage, point and linear samplers", [10, 30, 52.5f, 12.5f, 0, 0, 0, 0]);

            using var slots = new StructuredBuffer(GraphicsDevice, 4, 4, BufferShaderAccess.Read);
            slots.SetData(new uint[] { (uint)c, (uint)a, (uint)b, (uint)c });
            using var commands = new StructuredBuffer(GraphicsDevice, GraphicsDevice.IndexedIndirectCommandSize, 3, BufferShaderAccess.ReadWrite);
            commands.SetData(new uint[] { 6, 1, 0, 0, 0, 6, 1, 6, 0, 1, 6, 1, 12, 0, 2 });
            Clear();
            GraphicsDevice.SetVertexBuffer(_columns);
            GraphicsDevice.Indices = _indices;
            _effect!.Parameters["Slots"].SetValue(slots);
            _effect.CurrentTechnique = _effect.Techniques["Instance"];
            _effect.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.DrawIndexedPrimitivesIndirect(PrimitiveType.TriangleList, commands, 0, 3);
            Check("vertex stage at indirect instances", [50, 10, 30, 0, 0, 0, 0, 0]);

            Clear();
            _effect.CurrentTechnique = _effect.Techniques["TableOnly"];
            _effect.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.SetVertexBuffer(_fullScreen);
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, 1);
            Check("a program with only the table", [30, 30, 30, 30, 30, 30, 30, 30]);

            using var results = new StructuredBuffer(GraphicsDevice, 4, 4, BufferShaderAccess.ReadWrite);
            _effect.Parameters["Results"].SetValue(results);
            _effect.CurrentTechnique = _effect.Techniques["Read"];
            _effect.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.Dispatch(1, 1, 1);
            var read = new float[4];
            results.GetData<float>(read);
            Report("compute stage", read.SequenceEqual([50f, 10f, 30f, 50f]), string.Join(' ', read));

            _table.Remove(_textures[1]!);
            _textures[2]!.Dispose();
            _slotD = _table.Add(_textures[3]!);
            Report("a slot freed this frame is not reused at once", _slotD == 3, $"D took slot {_slotD}");
        }

        private void LastFrame()
        {
            if (_table == null)
                return;

            int e = _table.Add(_textures[4]!), f = _table.Add(_textures[5]!);
            Report("freed slots reused after the frames in flight", e == 1 && f == 2, $"E took {e}, F took {f}");
            Clear();
            SampleColumn(0, 1, 0);
            SampleColumn(1, 2, 0);
            SampleColumn(2, _slotD, 0);
            Check("reused slots read their new textures", [90, 110, 70, 0, 0, 0, 0, 0]);
        }
    }
}
