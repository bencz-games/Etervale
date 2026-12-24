using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// Verification of issue 031 of Etervale's MonoGame fork (monogame/issues/031-indirect-draws.md): indexed draws whose
// commands the GPU reads from a storage buffer, into an 8 × 4 Vector4 target read back and compared exactly. Command c
// of the geometry draws column c (six indices from 6c); its vertex shader writes Values[SV_InstanceID] = 10 + instance.
//  1. One command uploaded from the CPU: column 2 as instance 5.
//  2. Four commands at a byte offset of one command: columns 1, 3, 5 and 7 as instances 1 to 4, the third with an
//     instance count of 0 (column 5 stays empty).
//  3. A dispatch writes eight commands (column c as instance c) and a count of 5: the counted draw of at most 8
//     commands draws columns 0 to 4.
//  4. A count of 12 with at most 3 commands: columns 0 to 2.
//  5. Ordering: in one frame, commands A uploaded and drawn into one target, commands B uploaded into the same buffer
//     and drawn into another: the first shows A's column only, the second B's.
// Checks a device lacks the feature for are reported as skipped. Exit code: the number of failed checks (0 = pass).
using var game = new IndirectDrawRepro.ReproGame();
game.Run();
return game.Failures;

namespace IndirectDrawRepro
{
    internal sealed class ReproGame : Game
    {
        private const int Width = 8, Height = 4;
        private Effect? _effect;
        private VertexBuffer? _columns;
        private IndexBuffer? _indices;
        private StructuredBuffer? _values;
        private RenderTarget2D? _target;
        private RenderTarget2D? _second;

        public int Failures { get; private set; }

        public ReproGame()
        {
            _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 };
            Content.RootDirectory = "Content";
        }

        protected override void LoadContent()
        {
            _effect = Content.Load<Effect>("Indirect");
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
            _values = new StructuredBuffer(GraphicsDevice, 4, 16, BufferShaderAccess.Read);
            _values.SetData<float>(Enumerable.Range(0, 16).Select(i => 10f + i).ToArray());
            _target = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Vector4, DepthFormat.None);
            _second = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Vector4, DepthFormat.None);
        }

        private static uint[] Command(int column, int instance, int instanceCount = 1) =>
            [6, (uint)instanceCount, (uint)(column * 6), 0, (uint)instance];

        private void Begin(RenderTarget2D target)
        {
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(new Color(0, 0, 0, 0));
            GraphicsDevice.BlendState = BlendState.Opaque;
            GraphicsDevice.DepthStencilState = DepthStencilState.None;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            GraphicsDevice.SetVertexBuffer(_columns);
            GraphicsDevice.Indices = _indices;
            _effect!.Parameters["Values"].SetValue(_values);
            _effect.CurrentTechnique = _effect.Techniques["Column"];
            _effect.CurrentTechnique.Passes[0].Apply();
        }

        private void WriteCommands(StructuredBuffer commands, StructuredBuffer count, int drawCount)
        {
            _effect!.Parameters["Commands"].SetValue(commands);
            _effect.Parameters["Count"].SetValue(count);
            _effect.Parameters["DrawCount"].SetValue(drawCount);
            _effect.CurrentTechnique = _effect.Techniques["Commands"];
            _effect.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.Dispatch(1, 1, 1);
        }

        // expected: the instance drawn in each column, or -1 where nothing is.
        private void Check(string name, RenderTarget2D target, int[] expected)
        {
            GraphicsDevice.SetRenderTarget(null);
            var read = new Vector4[Width * Height];
            target.GetData(read);
            int wrong = 0;
            for (int i = 0; i < read.Length; i++)
            {
                var instance = expected[i % Width];
                if (read[i].X != (instance < 0 ? 0f : 10f + instance))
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

        private static bool Has(GraphicsDeviceFeatures features, GraphicsDeviceFeatures required, string name)
        {
            if ((features & required) == required)
                return true;
            Console.WriteLine($"SKIP {name}: the device lacks {required & ~features}");
            return false;
        }

        protected override void Draw(GameTime gameTime)
        {
            var features = GraphicsDevice.Features;
            Console.WriteLine($"Features: {features}");
            using var commands = new StructuredBuffer(GraphicsDevice, GraphicsDevice.IndexedIndirectCommandSize, 8, BufferShaderAccess.ReadWrite);
            using var count = new StructuredBuffer(GraphicsDevice, 4, 1, BufferShaderAccess.ReadWrite);
            const GraphicsDeviceFeatures firstInstance = GraphicsDeviceFeatures.DrawIndirectFirstInstance;
            const GraphicsDeviceFeatures multi = firstInstance | GraphicsDeviceFeatures.MultiDrawIndirect;

            if (Has(features, firstInstance, "one command from the CPU"))
            {
                commands.SetData<uint>(Command(2, 5));
                Begin(_target!);
                GraphicsDevice.DrawIndexedPrimitivesIndirect(PrimitiveType.TriangleList, commands, 0, 1);
                Check("one command from the CPU", _target!, [-1, -1, 5, -1, -1, -1, -1, -1]);
            }

            if (Has(features, multi, "four commands at an offset, one empty"))
            {
                commands.SetData<uint>([.. new uint[5], .. Command(1, 1), .. Command(3, 2), .. Command(5, 3, 0), .. Command(7, 4)]);
                Begin(_target!);
                GraphicsDevice.DrawIndexedPrimitivesIndirect(PrimitiveType.TriangleList, commands, GraphicsDevice.IndexedIndirectCommandSize, 4);
                Check("four commands at an offset, one empty", _target!, [-1, 1, -1, 2, -1, -1, -1, 4]);
            }

            if (Has(features, multi | GraphicsDeviceFeatures.DrawIndirectCount, "commands and counts written by a dispatch"))
            {
                WriteCommands(commands, count, 5);
                Begin(_target!);
                GraphicsDevice.DrawIndexedPrimitivesIndirectCount(PrimitiveType.TriangleList, commands, 0, count, 0, 8);
                Check("commands and count written by a dispatch", _target!, [0, 1, 2, 3, 4, -1, -1, -1]);

                WriteCommands(commands, count, 12);
                Begin(_target!);
                GraphicsDevice.DrawIndexedPrimitivesIndirectCount(PrimitiveType.TriangleList, commands, 0, count, 0, 3);
                Check("a count above the maximum", _target!, [0, 1, 2, -1, -1, -1, -1, -1]);
            }

            if (Has(features, firstInstance, "uploads ordered with the draws"))
            {
                commands.SetData<uint>(Command(0, 6));
                Begin(_target!);
                GraphicsDevice.DrawIndexedPrimitivesIndirect(PrimitiveType.TriangleList, commands, 0, 1);
                commands.SetData<uint>(Command(7, 9));
                Begin(_second!);
                GraphicsDevice.DrawIndexedPrimitivesIndirect(PrimitiveType.TriangleList, commands, 0, 1);
                Check("uploads ordered with the draws: first", _target!, [6, -1, -1, -1, -1, -1, -1, -1]);
                Check("uploads ordered with the draws: second", _second!, [-1, -1, -1, -1, -1, -1, -1, 9]);
            }

            Console.WriteLine($"{Failures} failed checks");
            Exit();
            base.Draw(gameTime);
        }
    }
}
