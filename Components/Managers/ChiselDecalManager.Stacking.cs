using System.Collections.Generic;
using Chisel.Core;
using Unity.Mathematics;

namespace Chisel.Components
{
    // Which decals overlap: only between those can their stacking order be seen
    public static partial class ChiselDecalManager
    {
        // A piece of a decal in world space, as a box that can be slanted: its middle, and from there to the middle of
        // three of its sides
        struct Slab
        {
            public float3   center;
            public float3x3 half;
            public float    radius;
        }

        // boxes less far into each other than this only touch
        const float kTouching = 1e-3f;

        static readonly List<Slab> s_Slabs = new();
        static readonly List<Slab> s_OtherSlabs = new();

        /// <summary>The decals that reach into the space a decal draws in, and itself, as of the last update: the lowest
        /// first. None for a decal that isn't drawn.</summary>
        public static void FindOverlapping(ChiselDecalBaseComponent decal, List<ChiselDecalBaseComponent> found)
        {
            found.Clear();
            if (decal == null || !s_DecalStates.TryGetValue(decal, out var state) || !IsDrawn(decal, state))
                return;
            GetSlabs(decal, state, s_Slabs);
            foreach (var other in s_Ordered)
            {
                if (ReferenceEquals(other, decal))
                {
                    found.Add(other);
                    continue;
                }
                // where it is first: of thousands of decals few are near, and asking Unity about each takes longer
                if (other is null || !s_DecalStates.TryGetValue(other, out var otherState))
                    continue;
                GetSlabs(other, otherState, s_OtherSlabs);
                if (AnyOverlap(s_Slabs, s_OtherSlabs) && IsDrawn(other, otherState) && ShareModel(decal, state, other, otherState))
                    found.Add(other);
            }
        }

        static bool IsDrawn(ChiselDecalBaseComponent decal, DecalState state)
        {
            return decal != null && decal.isActiveAndEnabled && (state.trimDecal is null || state.trimValid);
        }

        // A decal outside any model draws on every model of its scene
        static bool ShareModel(ChiselDecalBaseComponent decal, DecalState state, ChiselDecalBaseComponent other, DecalState otherState)
        {
            var model      = state.trimDecal != null ? state.trimModel : state.parentModel;
            var otherModel = otherState.trimDecal != null ? otherState.trimModel : otherState.parentModel;
            if (model != null && otherModel != null)
                return model == otherModel;
            return decal.gameObject.scene == other.gameObject.scene;
        }

        static void GetSlabs(ChiselDecalBaseComponent decal, DecalState state, List<Slab> slabs)
        {
            slabs.Clear();
            if (state.trimDecal is not null)
            {
                if (!state.trimValid || state.trimModel == null)
                    return;
                var modelToWorld = (float4x4)state.trimModel.transform.localToWorldMatrix;
                foreach (var piece in state.trimPieces)
                    Add(slabs, math.mul(modelToWorld, piece.decalToTree), piece.settings);
                return;
            }
            var settings = decal.StoredSettings;
            if (state.polygonDecal is not null)
            {
                if (state.corners.Count == 0)
                    return;
                // the box round its outline
                float2 min = state.corners[0], max = min;
                foreach (var corner in state.corners)
                {
                    min = math.min(min, corner);
                    max = math.max(max, corner);
                }
                settings.projection = ChiselDecalProjection.Polygon;
                settings.center.xy  = (min + max) * 0.5f;
                settings.size.xy    = max - min;
            }
            var toWorld = (float4x4)state.localToWorld;
            Add(slabs, toWorld, settings);
            if (state.copies.Count == 0 || state.parentModel == null)
                return;
            var fromModel = (float4x4)state.parentModel.transform.localToWorldMatrix;
            var toModel   = math.mul(math.inverse(fromModel), toWorld);
            foreach (var copy in state.copies)
                Add(slabs, math.mul(fromModel, math.mul(copy, toModel)), settings);
        }

        static void Add(List<Slab> slabs, float4x4 toWorld, in ChiselDecalSettings settings)
        {
            var size = math.abs(settings.size);
            if (settings.projection == ChiselDecalProjection.Omni)
                size = size.z;
            else
            {
                toWorld = math.mul(toWorld, ChiselDecalSettings.SkewMatrix(settings.skew));
                // as wide as its far end
                if (settings.projection == ChiselDecalProjection.Perspective && size.y > 0)
                    size.xy *= 1 + size.z * math.tan(math.radians(settings.fieldOfView) * 0.5f) / size.y;
            }
            var half = new float3x3(toWorld.c0.xyz * size.x, toWorld.c1.xyz * size.y, toWorld.c2.xyz * size.z) * 0.5f;
            slabs.Add(new Slab
            {
                center = math.transform(toWorld, settings.center),
                half   = half,
                radius = math.length(half.c0) + math.length(half.c1) + math.length(half.c2)
            });
        }

        static bool AnyOverlap(List<Slab> slabs, List<Slab> others)
        {
            foreach (var slab in slabs)
            {
                foreach (var other in others)
                {
                    if (math.distance(slab.center, other.center) < slab.radius + other.radius && Overlap(slab, other))
                        return true;
                }
            }
            return false;
        }

        // Two boxes are apart when they are along the normal of a side of either, or square to an edge of both
        static bool Overlap(in Slab a, in Slab b)
        {
            var offset = b.center - a.center;
            for (int i = 0; i < 3; i++)
            {
                if (AreApart(math.cross(a.half[(i + 1) % 3], a.half[(i + 2) % 3]), offset, a, b) ||
                    AreApart(math.cross(b.half[(i + 1) % 3], b.half[(i + 2) % 3]), offset, a, b))
                    return false;
                for (int j = 0; j < 3; j++)
                {
                    if (AreApart(math.cross(a.half[i], b.half[j]), offset, a, b))
                        return false;
                }
            }
            return true;
        }

        static bool AreApart(float3 axis, float3 offset, in Slab a, in Slab b)
        {
            axis = math.normalizesafe(axis);
            // edges along each other have no direction square to both
            if (math.all(axis == 0))
                return false;
            var reach = math.csum(math.abs(math.mul(axis, a.half))) + math.csum(math.abs(math.mul(axis, b.half)));
            return math.abs(math.dot(axis, offset)) > reach - kTouching;
        }
    }
}
