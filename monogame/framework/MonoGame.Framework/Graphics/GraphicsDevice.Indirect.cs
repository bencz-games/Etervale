// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

// Etervale fork: indirect draws (monogame/issues/031-indirect-draws.md).

using System;
using MonoGame.Interop;

namespace Microsoft.Xna.Framework.Graphics
{
    /// <summary>The optional features the device was created with.</summary>
    [Flags]
    public enum GraphicsDeviceFeatures
    {
        /// <summary>None of them.</summary>
        None = 0,

        /// <summary>An indirect draw records more than one command.</summary>
        MultiDrawIndirect = 1,

        /// <summary>An indirect draw command's first instance may be other than 0.</summary>
        DrawIndirectFirstInstance = 2,

        /// <summary><see cref="GraphicsDevice.DrawIndexedPrimitivesIndirectCount"/> is available.</summary>
        DrawIndirectCount = 4,

        /// <summary><see cref="GraphicsDevice.TextureTable"/> is available (issue 032).</summary>
        TextureTable = 8,
    }

    public partial class GraphicsDevice
    {
        /// <summary>The size in bytes of one indexed indirect draw command: five <c>uint</c>s.</summary>
        public const int IndexedIndirectCommandSize = 20;

        private GraphicsDeviceFeatures? _features;
        private int _maxDrawIndirectCount;

        /// <summary>The optional features the device was created with.</summary>
        public unsafe GraphicsDeviceFeatures Features => _features ??= (GraphicsDeviceFeatures)MGG.GraphicsDevice_GetFeatures(Handle);

        /// <summary>
        /// The most commands one indirect draw may draw: 1 without <see cref="GraphicsDeviceFeatures.MultiDrawIndirect"/>.
        /// A count the GPU writes for <see cref="DrawIndexedPrimitivesIndirectCount"/> must stay within it too.
        /// </summary>
        public unsafe int MaxDrawIndirectCount =>
            _maxDrawIndirectCount > 0 ? _maxDrawIndirectCount : _maxDrawIndirectCount = MGG.GraphicsDevice_GetMaxDrawIndirectCount(Handle);

        /// <summary>
        /// Draws <paramref name="drawCount"/> indexed commands from the bound vertex and index buffers, read by the GPU
        /// from <paramref name="arguments"/> at <paramref name="byteOffset"/>: each the five <c>uint</c>s index count,
        /// instance count, first index, vertex offset and first instance (<see cref="IndexedIndirectCommandSize"/>
        /// bytes), typically written by an earlier dispatch. A vertex shader's <c>SV_InstanceID</c> counts from the
        /// command's first instance, so the first instance can name the command's own data in a storage buffer.
        /// </summary>
        /// <exception cref="NotSupportedException">More commands than <see cref="MaxDrawIndirectCount"/>.</exception>
        public unsafe void DrawIndexedPrimitivesIndirect(PrimitiveType primitiveType, StructuredBuffer arguments, int byteOffset, int drawCount)
        {
            ValidateIndirect(arguments, byteOffset, drawCount);
            if (drawCount == 0)
                return;

            ApplyState(true);
            MGG.GraphicsDevice_DrawIndexedIndirect(Handle, primitiveType, arguments.Handle, byteOffset, drawCount);
            unchecked
            {
                _graphicsMetrics._drawCount++;
            }
        }

        /// <summary>
        /// Like <see cref="DrawIndexedPrimitivesIndirect"/>, drawing as many commands as the <c>uint</c> at
        /// <paramref name="countOffset"/> in <paramref name="count"/> says (written by the GPU), at most
        /// <paramref name="maxDrawCount"/>.
        /// </summary>
        /// <exception cref="NotSupportedException">
        /// The device lacks <see cref="GraphicsDeviceFeatures.DrawIndirectCount"/>, or <paramref name="maxDrawCount"/> is
        /// above <see cref="MaxDrawIndirectCount"/>.
        /// </exception>
        public unsafe void DrawIndexedPrimitivesIndirectCount(PrimitiveType primitiveType, StructuredBuffer arguments, int byteOffset,
            StructuredBuffer count, int countOffset, int maxDrawCount)
        {
            ValidateIndirect(arguments, byteOffset, maxDrawCount);
            ValidateIndirectBuffer(count, nameof(count), countOffset, 4);
            if ((Features & GraphicsDeviceFeatures.DrawIndirectCount) == 0)
                throw new NotSupportedException("The device has no indirect draw count (GraphicsDeviceFeatures.DrawIndirectCount).");
            if (maxDrawCount == 0)
                return;

            ApplyState(true);
            MGG.GraphicsDevice_DrawIndexedIndirectCount(Handle, primitiveType, arguments.Handle, byteOffset, count.Handle, countOffset, maxDrawCount);
            unchecked
            {
                _graphicsMetrics._drawCount++;
            }
        }

        private void ValidateIndirect(StructuredBuffer arguments, int byteOffset, int drawCount)
        {
            if (_vertexShader == null)
                throw new InvalidOperationException("Vertex shader must be set before an indirect draw.");
            if (_vertexBuffers.Count == 0)
                throw new InvalidOperationException("Vertex buffer must be set before an indirect draw.");
            if (_indexBuffer == null)
                throw new InvalidOperationException("Index buffer must be set before an indirect draw.");
            if (drawCount < 0)
                throw new ArgumentOutOfRangeException(nameof(drawCount));
            ValidateIndirectBuffer(arguments, nameof(arguments), byteOffset, (long)drawCount * IndexedIndirectCommandSize);
            if (drawCount > MaxDrawIndirectCount)
                throw new NotSupportedException($"The device draws at most {MaxDrawIndirectCount} indirect commands at a time (GraphicsDeviceFeatures.MultiDrawIndirect).");
        }

        // The arguments or count of an indirect draw or dispatch: bytes at a multiple of 4 inside a ReadWrite buffer.
        private static void ValidateIndirectBuffer(StructuredBuffer buffer, string name, int byteOffset, long bytes)
        {
            if (buffer == null)
                throw new ArgumentNullException(name);
            if (buffer.IsDisposed)
                throw new ObjectDisposedException(name);
            if (buffer.ShaderAccess != BufferShaderAccess.ReadWrite)
                throw new ArgumentException("Indirect arguments and counts live in a BufferShaderAccess.ReadWrite buffer.", name);
            if (byteOffset < 0 || (byteOffset % 4) != 0 || byteOffset + bytes > buffer.SizeInBytes)
                throw new ArgumentOutOfRangeException(name, "The arguments lie at a multiple of 4 bytes inside the buffer.");
        }
    }
}
