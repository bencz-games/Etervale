// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

// Etervale fork: where the last Present's time went (monogame/issues/029-present-timings.md).

using MonoGame.Interop;

namespace Microsoft.Xna.Framework.Graphics
{
    /// <summary>Milliseconds the last <see cref="GraphicsDevice.Present()"/> spent in each of its steps.</summary>
    public readonly struct PresentTimings
    {
        /// <summary>Creates the timings.</summary>
        public PresentTimings(float submit, float queuePresent, float fenceWait, float acquire)
        {
            Submit = submit;
            QueuePresent = queuePresent;
            FenceWait = fenceWait;
            Acquire = acquire;
        }

        /// <summary>Ending and submitting the frame's commands.</summary>
        public float Submit { get; }

        /// <summary>
        /// Handing the frame's image to the presentation engine (vkQueuePresentKHR); some drivers wait here for the
        /// display under vertical sync.
        /// </summary>
        public float QueuePresent { get; }

        /// <summary>
        /// Waiting for the frame in flight whose resources the next frame reuses to complete: the GPU still drawing it,
        /// or, under vertical sync on drivers that start it only once the display frees an image (NVIDIA on Windows), the
        /// display.
        /// </summary>
        public float FenceWait { get; }

        /// <summary>Acquiring the next frame's swapchain image; some drivers wait here for the display under vertical sync.</summary>
        public float Acquire { get; }
    }

    public partial class GraphicsDevice
    {
        // False after a Present that had no frame to present (no device call since the last one).
        private bool _presentTimed;

        /// <summary>Where the last <see cref="Present()"/>'s time went; zero when it had no frame to present.</summary>
        public unsafe PresentTimings PresentTimings
        {
            get
            {
                if (!_presentTimed)
                    return default;

                var timings = stackalloc float[4];
                MGG.GraphicsDevice_GetPresentTimings(Handle, timings);
                return new PresentTimings(timings[0], timings[1], timings[2], timings[3]);
            }
        }
    }
}
