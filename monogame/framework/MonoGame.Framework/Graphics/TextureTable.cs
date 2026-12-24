// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

// Etervale fork: the texture table (monogame/issues/032-texture-table.md).

using System;
using MonoGame.Interop;

namespace Microsoft.Xna.Framework.Graphics
{
    /// <summary>
    /// The device's table of textures and samplers that shaders index instead of binding (bindless): HLSL declares
    /// <c>[[vk::binding(0, 2)]] Texture2D TableTextures[];</c> and <c>[[vk::binding(1, 2)]] SamplerState
    /// TableSamplers[];</c> and samples <c>TableTextures[i].Sample(TableSamplers[j], uv)</c>, the indices coming from
    /// the draw's data (constants, a storage buffer read at <c>SV_InstanceID</c>). One table per device, bound to every
    /// shader that declares it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A texture keeps its slot until <see cref="Remove"/> or its disposal; the slot is then reused once the frames in
    /// flight that may read it are done, and the texture's destruction waits as long. A shader must not read a slot
    /// whose texture was removed. The table holds 2D textures of one layer in their sampled state: a render target is
    /// read the same way as through a texture parameter, after the pass that draws it.
    /// </para>
    /// <para>
    /// An index that may differ between the invocations of one draw or dispatch (per instance, per vertex, per pixel,
    /// per thread) goes through <c>NonUniformResourceIndex</c>; one that is the same for the whole draw (a constant)
    /// needs nothing. Add and Remove may be called from any thread, SetSampler from the thread that draws.
    /// </para>
    /// </remarks>
    public sealed class TextureTable
    {
        /// <summary>The number of sampler slots.</summary>
        public const int SamplerSlots = 16;

        private readonly GraphicsDevice _device;
        private readonly SamplerState[] _samplers = new SamplerState[SamplerSlots];
        private readonly System.Collections.Generic.Dictionary<SamplerState, SamplerState> _clones = new();

        internal TextureTable(GraphicsDevice device, int capacity)
        {
            _device = device;
            Capacity = capacity;
        }

        /// <summary>The most textures the table holds at once.</summary>
        public int Capacity { get; }

        /// <summary>The texture's slot, added to the table if it is not in it yet.</summary>
        /// <exception cref="ArgumentException">
        /// The texture has more than one layer, or is a render target presented outside MonoGame.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Every slot is taken or was freed too recently (a frame in flight may still read it).
        /// </exception>
        public unsafe int Add(Texture2D texture)
        {
            if (texture == null)
                throw new ArgumentNullException(nameof(texture));
            if (texture.IsDisposed)
                throw new ObjectDisposedException(nameof(texture));
            if (texture.GraphicsDevice != _device)
                throw new ArgumentException("The texture belongs to another device.", nameof(texture));
            if (texture.ArraySize > 1)
                throw new ArgumentException("The texture table holds textures of one layer.", nameof(texture));

            var index = MGG.TextureTable_Add(_device.Handle, texture.Handle);
            if (index == -2)
                throw new ArgumentException("The texture does not rest in the sampled layout.", nameof(texture));
            if (index < 0)
                throw new InvalidOperationException(
                    $"No slot of the texture table is free ({Capacity} slots; freed slots wait for the frames in " +
                    "flight).");
            return index;
        }

        /// <summary>Takes the texture out of the table; nothing happens if it is not in it.</summary>
        public unsafe void Remove(Texture texture)
        {
            if (texture == null)
                throw new ArgumentNullException(nameof(texture));
            if (!texture.IsDisposed)
                MGG.TextureTable_Remove(_device.Handle, texture.Handle);
        }

        /// <summary>
        /// Puts a sampler state into sampler slot <paramref name="slot"/>. A slot that a frame recorded or in flight
        /// may read must not change: set the slots once, before drawing with them.
        /// </summary>
        public unsafe void SetSampler(int slot, SamplerState state)
        {
            if ((uint)slot >= SamplerSlots)
                throw new ArgumentOutOfRangeException(nameof(slot));
            if (state == null)
                throw new ArgumentNullException(nameof(state));

            if (state.IsDefaultStateObject)
            {
                if (!_clones.TryGetValue(state, out var clone))
                    _clones.Add(state, clone = state.Clone());
                state = clone;
            }
            if (_samplers[slot] == state)
                return;

            state.BindToGraphicsDevice(_device);
            _samplers[slot] = state;
            MGG.TextureTable_SetSampler(_device.Handle, slot, state.GetHandle(_device));
        }
    }

    public partial class GraphicsDevice
    {
        private TextureTable _textureTable;
        private bool _textureTableQueried;

        /// <summary>
        /// The device's texture table, null when it lacks <see cref="GraphicsDeviceFeatures.TextureTable"/>.
        /// </summary>
        public unsafe TextureTable TextureTable
        {
            get
            {
                if (!_textureTableQueried)
                {
                    _textureTableQueried = true;
                    if ((Features & GraphicsDeviceFeatures.TextureTable) != 0)
                        _textureTable = new TextureTable(this, MGG.TextureTable_Capacity(Handle));
                }
                return _textureTable;
            }
        }
    }
}
