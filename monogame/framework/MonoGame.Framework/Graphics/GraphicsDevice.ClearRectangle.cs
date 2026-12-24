// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

// Etervale fork: clearing a rectangle of the render targets (monogame/issues/028-rectangle-clear.md).

using MonoGame.Interop;

namespace Microsoft.Xna.Framework.Graphics
{
    public partial class GraphicsDevice
    {
        /// <summary>
        /// Clears <paramref name="rectangle"/> (in pixels, clipped to the targets) of the bound render targets and
        /// leaves the rest of them as they are, whatever the viewport and scissor; <see cref="Clear(ClearOptions,
        /// Vector4, float, int)"/> clears them whole.
        /// </summary>
        public unsafe void Clear(Rectangle rectangle, ClearOptions options, Vector4 color, float depth, int stencil)
        {
            BeginFrame();
            PlatformBeginApplyState();
            MGG.GraphicsDevice_ClearRectangle(Handle, options, ref color, depth, stencil,
                rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);

            unchecked
            {
                _graphicsMetrics._clearCount++;
            }
        }
    }
}
