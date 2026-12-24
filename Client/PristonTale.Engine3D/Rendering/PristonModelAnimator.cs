using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Formats;
using PristonTale.Engine3D.Numerics;

namespace PristonTale.Engine3D.Rendering;

public sealed class PristonModelAnimator : IActorAnimator
{
    private static readonly ConditionalWeakTable<PristonModel, PreparedRig> PreparedRigs = new();

    private readonly PreparedRig _rig;
    private readonly Matrix[] _transforms;
    private readonly int[] _rotationSegments;
    private readonly int[] _positionSegments;
    private readonly int[] _scaleSegments;

    public PristonModelAnimator(PristonModel model)
    {
        var count = model.Objects.Count;
        _rig = PreparedRigs.GetValue(model, static source => new PreparedRig(source));
        _transforms = new Matrix[count];
        _rotationSegments = new int[count];
        _positionSegments = new int[count];
        _scaleSegments = new int[count];
    }

    public int ObjectCount => _transforms.Length;

    // rotationEnd is the playing motion's last tick: a rotation key past it is not interpolated toward, the key before it
    // holds, so a motion never turns toward the first pose of the motion stored after it. Position and scale keep sampling.
    public Matrix[] Evaluate(float frame, float rotationEnd = float.PositiveInfinity)
    {
        var order = _rig.EvaluationOrder;
        for (var orderIndex = 0; orderIndex < order.Length; orderIndex++)
        {
            var index = order[orderIndex];
            var channels = _rig.Channels[index];
            var parent = _rig.ParentIndices[index];
            if (channels is null || !TrySampleObjectTransform(index, channels, frame, rotationEnd, out var local))
            {
                // Static objects, and animated ones with no keys in the motion segment holding this frame, take their
                // bind pose: stored in absolute space, so relative to the parent's bind transform (PreparedRig.BindLocals).
                local = _rig.BindLocals[index];
            }

            _transforms[index] = parent < 0 ? local : PristonSimd.Multiply(local, _transforms[parent]);
        }

        return _transforms;
    }

    // A skeleton merged from several motion files keeps, per object and channel, the key range of each file. Only the
    // range holding the frame is sampled; a channel with none takes its base value (rotation, position) or no scale.
    private bool TrySampleObjectTransform(int objectIndex, Channels channels, float frame, float rotationEnd, out Matrix local)
    {
        KeyWindow rotationWindow;
        KeyWindow positionWindow;
        KeyWindow scaleWindow;
        if (channels.RotationSegments.Length > 0)
        {
            rotationWindow = SelectWindow(channels.RotationSegments, channels.RotationFrames, frame);
            positionWindow = SelectWindow(channels.PositionSegments, channels.PositionFrames, frame);
            scaleWindow = SelectWindow(channels.ScaleSegments, channels.ScaleFrames, frame);
            // A scale range that starts at the first key does not make the object active on its own.
            if (rotationWindow.IsEmpty && positionWindow.IsEmpty && (scaleWindow.IsEmpty || scaleWindow.First == 0))
            {
                local = default;
                return false;
            }
        }
        else
        {
            rotationWindow = new KeyWindow(0, channels.RotationFrames.Length);
            positionWindow = new KeyWindow(0, channels.PositionFrames.Length);
            scaleWindow = new KeyWindow(0, channels.ScaleFrames.Length);
        }

        var rotation = SampleRotationMatrix(objectIndex, channels, frame, rotationWindow, rotationEnd);
        var scale = SampleVector(ref _scaleSegments[objectIndex], channels.ScaleFrames, channels.Scales, frame, scaleWindow, Vector3.One);
        local = rotation * Matrix.CreateScale(scale);
        local.Translation = SampleVector(ref _positionSegments[objectIndex], channels.PositionFrames, channels.Positions, frame, positionWindow,
            channels.BasePosition);
        return true;
    }

    // The keys of the first range holding frame, extended past the range's end until a key reaches it: the sampler brackets
    // with the next key, so a short channel interpolates toward that key before its range ends.
    private static KeyWindow SelectWindow(PristonMotionSegment[] segments, int[] frames, float frame)
    {
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            if (segment.KeyCount <= 0 || frame < segment.StartFrame || frame >= segment.EndFrame)
            {
                continue;
            }

            var first = Math.Clamp(segment.KeyIndex, 0, frames.Length);
            var end = Math.Min(frames.Length, first + segment.KeyCount);
            while (end > first && end < frames.Length && frames[end - 1] < segment.EndFrame)
            {
                end++;
            }

            return new KeyWindow(first, end);
        }

        return default;
    }

    // The previous-rotation matrices hold absolute cumulative orientations; interpolating converted deltas would drift.
    private Matrix SampleRotationMatrix(int objectIndex, Channels channels, float frame, KeyWindow window, float rotationEnd)
    {
        var frames = channels.RotationFrames;
        var previous = channels.PreviousRotations;
        var quaternions = channels.Quaternions;
        if (previous.Length == 0)
        {
            return quaternions.Length > 0 ? Matrix.CreateFromQuaternion(quaternions[0]) : channels.BaseRotation;
        }

        var end = Math.Min(window.End, previous.Length);
        if (end <= window.First)
        {
            return channels.BaseRotation;
        }

        if (end - window.First == 1 || frame <= frames[window.First])
        {
            _rotationSegments[objectIndex] = window.First;
            return previous[window.First];
        }

        var segment = SeekSegment(frames, frame, _rotationSegments[objectIndex], window.First, end);
        _rotationSegments[objectIndex] = segment;
        var next = segment + 1;
        if (frame < frames[next])
        {
            if (frames[next] > rotationEnd)
            {
                return previous[segment];
            }

            var amount = (frame - frames[segment]) / (frames[next] - frames[segment]);
            var quaternionIndex = Math.Min(segment, quaternions.Length - 1);
            var qa = quaternions[quaternionIndex];
            var qb = next < quaternions.Length ? quaternions[next] : qa;
            return Matrix.CreateFromQuaternion(Quaternion.Slerp(qa, qb, amount));
        }

        return previous[end - 1];
    }

    // A position or scale channel at frame: the bracketing keys interpolated, held at the window's ends.
    private static Vector3 SampleVector(ref int hint, int[] frames, Vector3[] values, float frame, KeyWindow window, Vector3 fallback)
    {
        if (window.IsEmpty)
        {
            return fallback;
        }

        if (window.End - window.First == 1 || frame <= frames[window.First])
        {
            hint = window.First;
            return values[window.First];
        }

        var segment = SeekSegment(frames, frame, hint, window.First, window.End);
        hint = segment;
        var next = segment + 1;
        if (frame < frames[next])
        {
            var amount = (frame - frames[segment]) / (frames[next] - frames[segment]);
            return Vector3.Lerp(values[segment], values[next], amount);
        }

        return values[window.End - 1];
    }

    // The key pair [segment, segment + 1] bracketing frame within frames[first..end), starting from the last one used.
    private static int SeekSegment(int[] frames, float frame, int hint, int first, int end)
    {
        var segment = Math.Clamp(hint, first, end - 2);
        while (segment > first && frame < frames[segment])
        {
            segment--;
        }

        while (segment < end - 2 && frame >= frames[segment + 1])
        {
            segment++;
        }

        return segment;
    }

    private readonly record struct KeyWindow(int First, int End)
    {
        public bool IsEmpty => End <= First;
    }

    // An animated object's channels as flat arrays: the key frames apart from their values, so sampling reads arrays
    // instead of lists of key records.
    private sealed class Channels
    {
        public Channels(PristonModelObject obj, Quaternion[] quaternions)
        {
            RotationFrames = obj.RotationKeys.Select(static key => key.Frame).ToArray();
            PreviousRotations = obj.PreviousRotationMatrices.ToArray();
            Quaternions = quaternions;
            PositionFrames = obj.PositionKeys.Select(static key => key.Frame).ToArray();
            Positions = obj.PositionKeys.Select(static key => key.Position).ToArray();
            ScaleFrames = obj.ScaleKeys.Select(static key => key.Frame).ToArray();
            Scales = obj.ScaleKeys.Select(static key => key.Scale).ToArray();
            RotationSegments = obj.RotationSegments.ToArray();
            PositionSegments = obj.PositionSegments.ToArray();
            ScaleSegments = obj.ScaleSegments.ToArray();
            BaseRotation = obj.BaseRotation;
            BasePosition = obj.BasePosition;
        }

        public int[] RotationFrames { get; }
        public Matrix[] PreviousRotations { get; }
        public Quaternion[] Quaternions { get; }
        public int[] PositionFrames { get; }
        public Vector3[] Positions { get; }
        public int[] ScaleFrames { get; }
        public Vector3[] Scales { get; }
        public PristonMotionSegment[] RotationSegments { get; }
        public PristonMotionSegment[] PositionSegments { get; }
        public PristonMotionSegment[] ScaleSegments { get; }
        public Matrix BaseRotation { get; }
        public Vector3 BasePosition { get; }
    }

    private sealed class PreparedRig
    {
        public PreparedRig(PristonModel model)
        {
            var count = model.Objects.Count;
            ParentIndices = new int[count];
            BindLocals = new Matrix[count];
            Channels = new Channels[count];
            var byName = model.ObjectIndexByName();

            for (var index = 0; index < count; index++)
            {
                var obj = model.Objects[index];
                if (obj.IsAnimated)
                {
                    Channels[index] = new Channels(obj, PrepareRotationQuaternions(obj));
                }

                if (obj.ParentName.Length > 0 && byName.TryGetValue(obj.ParentName, out var parent))
                {
                    ParentIndices[index] = parent;
                    BindLocals[index] = PristonSimd.Multiply(obj.Transform, Matrix.Invert(model.Objects[parent].Transform));
                }
                else
                {
                    ParentIndices[index] = -1;
                    BindLocals[index] = obj.Transform;
                }
            }

            EvaluationOrder = BuildEvaluationOrder(ParentIndices, model.Path);
        }

        public int[] ParentIndices { get; }
        // Each object's bind pose relative to its parent's bind transform (its own transform for a root).
        public Matrix[] BindLocals { get; }
        // The animated objects' channels (null for a static one).
        public Channels[] Channels { get; }
        public int[] EvaluationOrder { get; }

        private static Quaternion[] PrepareRotationQuaternions(PristonModelObject obj)
        {
            if (obj.PreviousRotationMatrices.Count == 0)
            {
                return obj.RotationKeys.Count == 0 ? [] : [obj.RotationKeys[0].Rotation];
            }

            var quaternions = new Quaternion[obj.PreviousRotationMatrices.Count];
            for (var index = 0; index < quaternions.Length; index++)
            {
                quaternions[index] = Quaternion.CreateFromRotationMatrix(obj.PreviousRotationMatrices[index]);
            }

            return quaternions;
        }

        private static int[] BuildEvaluationOrder(ReadOnlySpan<int> parents, string modelPath)
        {
            var order = new int[parents.Length];
            var state = new byte[parents.Length];
            var count = 0;
            for (var index = 0; index < parents.Length; index++)
            {
                Visit(index, parents, state, order, ref count, modelPath);
            }

            return order;
        }

        private static void Visit(
            int index,
            ReadOnlySpan<int> parents,
            Span<byte> state,
            Span<int> order,
            ref int count,
            string modelPath)
        {
            if (state[index] == 2)
            {
                return;
            }

            if (state[index] == 1)
            {
                throw new InvalidDataException($"Animation hierarchy cycle at object {index} in '{modelPath}'.");
            }

            state[index] = 1;
            var parent = parents[index];
            if (parent >= 0)
            {
                Visit(parent, parents, state, order, ref count, modelPath);
            }

            state[index] = 2;
            order[count] = index;
            count++;
        }
    }
}
