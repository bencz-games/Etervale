// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

using System;
using System.Runtime.InteropServices;

namespace Microsoft.Xna.Framework.Graphics
{
    internal partial class ConstantBuffer : GraphicsResource
    {
        private readonly byte[] _buffer;

        private readonly int[] _parameters;

        private readonly int[] _offsets;

        private readonly string _name;

        private ulong _stateKey;

        private bool _dirty;
        private bool Dirty
        {
            get { return _dirty; }
        }

        public ConstantBuffer(ConstantBuffer cloneSource)
        {
            GraphicsDevice = cloneSource.GraphicsDevice;

            // Share the immutable types.
            _name = cloneSource._name;
            _parameters = cloneSource._parameters;
            _offsets = cloneSource._offsets;

            // Clone the mutable types.
            _buffer = (byte[])cloneSource._buffer.Clone();
            PlatformInitialize();
        }

        public ConstantBuffer(GraphicsDevice device,
                              int sizeInBytes,
                              int[] parameterIndexes,
                              int[] parameterOffsets,
                              string name)
        {
            GraphicsDevice = device;

            _buffer = new byte[sizeInBytes];

            _parameters = parameterIndexes;
            _offsets = parameterOffsets;

            _name = name;

            PlatformInitialize();
        }

        internal void Clear()
        {
            PlatformClear();
        }

        // Etervale fork (monogame/issues/020): data is the parameter's float[] or int[] (Effect.ReadParameters gives every
        // numeric parameter one), so no non-array case remains.
        private void SetData(int offset, int rows, int columns, Array data)
        {
            // Shader registers are always 4 bytes and all the
            // incoming data objects should be 4 bytes per element.
            const int elementSize = 4;
            const int rowSize = elementSize * 4;

            // Take care of a single element.
            if (rows == 1 && columns == 1)
            {
                Buffer.BlockCopy(data, 0, _buffer, offset, elementSize);
            }


            // Take care of the single copy case!
            else if (rows == 1 || (rows == 4 && columns == 4)) {
                Buffer.BlockCopy(data, 0, _buffer, offset, rows*columns*elementSize);
            } else
            {
                var stride = (columns*elementSize);
                for (var y = 0; y < rows; y++)
                    Buffer.BlockCopy(data, stride*y, _buffer, offset + (rowSize*y), columns*elementSize);
            }
        }

        private int SetParameter(int offset, EffectParameter param)
        {
            const int elementSize = 4;
            const int rowSize = elementSize * 4;

            var rowsUsed = 0;

            var elements = param.Elements;
            if (elements.Count > 0 && IsRowArray(elements))
            {
                // Etervale fork (monogame/issues/020): an array of scalars or vectors, one register row an element,
                // copies each element in a single span copy.
                var target = _buffer.AsSpan();
                for (var i = 0; i < elements.Count; i++)
                {
                    var element = elements[i];
                    var data = ((float[])element.Data).AsSpan(0, element.ColumnCount);
                    MemoryMarshal.AsBytes(data).CopyTo(target.Slice(offset + i * rowSize));
                }

                rowsUsed = elements.Count;
            }
            else if (elements.Count > 0)
            {
                for (var i=0; i < elements.Count; i++)
                {
                    var rowsUsedSubParam = SetParameter(offset, elements[i]);
                    offset += rowsUsedSubParam * rowSize;
                    rowsUsed += rowsUsedSubParam;
                }
            }
            else if (param.Data != null)
            {
                switch (param.ParameterType)
                {
                    case EffectParameterType.Single:
                    case EffectParameterType.Int32:
                    case EffectParameterType.Bool:
                        // Etervale fork (monogame/issues/020): SetValue(Matrix) stores a matrix transposed for HLSL's
                        // default column-major packing, which every effect of the game keeps: one register per column.
                        if (param.ParameterClass == EffectParameterClass.Matrix)
                        {
                            rowsUsed = param.ColumnCount;
                            SetData(offset, param.ColumnCount, param.RowCount, (Array)param.Data);
                        }
                        else
                        {
                            rowsUsed = param.RowCount;
                            SetData(offset, param.RowCount, param.ColumnCount, (Array)param.Data);
                        }
                        break;
                    default:
                        throw new NotSupportedException("Not supported!");
                }
            }

            return rowsUsed;
        }

        // Etervale fork (monogame/issues/020): an array whose elements each fill one register row of floats.
        private static bool IsRowArray(EffectParameterCollection elements)
        {
            var first = elements[0];
            return first.Elements.Count == 0 && first.ParameterType == EffectParameterType.Single && first.RowCount == 1
                && first.ParameterClass is EffectParameterClass.Scalar or EffectParameterClass.Vector && first.Data is float[];
        }

        public void Update(EffectParameterCollection parameters)
        {
            // If our state key becomes larger than the 
            // next state key then the keys have rolled 
            // over and we need to reset.
            if (_stateKey > EffectParameter.NextStateKey)
                _stateKey = 0;
            
            for (var p = 0; p < _parameters.Length; p++)
            {
                var index = _parameters[p];
                var param = parameters[index];

                if (param.StateKey < _stateKey)
                    continue;

                var offset = _offsets[p];
                _dirty = true;

                SetParameter(offset, param);
            }

            _stateKey = EffectParameter.NextStateKey;
        }
    }
}
