using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Numerics;

namespace PristonTale.Engine3D.Rendering;

// A legacy actor's world bounds from boxes per palette bone: a legacy vertex follows its one bone, so each bone's
// vertices' bind-space box under that bone's matrix holds every vertex it moves, and their union is far tighter than the
// whole bind box under every bone.
internal static class PristonActorBounds
{
    // Each palette bone's vertices' bind-space box, and the bones some vertex follows.
    public static (BoundingBox[] Bounds, int[] Bones) ForBones(IEnumerable<PristonSkinnedVertex[]> meshes, int boneCount)
    {
        var bounds = new BoundingBox[boneCount];
        var used = new bool[boneCount];
        foreach (var vertices in meshes)
        {
            foreach (var vertex in vertices)
            {
                var bone = Math.Clamp((int)vertex.BoneIndex, 0, boneCount - 1);
                bounds[bone] = used[bone]
                    ? new BoundingBox(Vector3.Min(bounds[bone].Min, vertex.Position), Vector3.Max(bounds[bone].Max, vertex.Position))
                    : new BoundingBox(vertex.Position, vertex.Position);
                used[bone] = true;
            }
        }

        return (bounds, Enumerable.Range(0, boneCount).Where(bone => used[bone]).ToArray());
    }

    // The union of each listed bone's box under its own matrix, widened by the distortion's wobble (Surface.fx,
    // ActorParams.x).
    public static BoundingBox World(BoundingBox[] boxes, int[] bones, Matrix[] palette)
    {
        var bounds = PristonSimd.TransformBounds(boxes[bones[0]], palette.AsSpan(bones[0], 1));
        for (var index = 1; index < bones.Length; index++)
        {
            var bone = bones[index];
            var box = PristonSimd.TransformBounds(boxes[bone], palette.AsSpan(bone, 1));
            bounds = new BoundingBox(Vector3.Min(bounds.Min, box.Min), Vector3.Max(bounds.Max, box.Max));
        }

        var wobble = new Vector3(ActorShade.WobbleAmplitude);
        return new BoundingBox(bounds.Min - wobble, bounds.Max + wobble);
    }
}
