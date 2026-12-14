using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Chisel.Core
{
    // For the texture of a face that narrows from one of its edges to the parallel edge opposite: makes it as wide
    // everywhere as it is halfway, so that the texture goes evenly from one of its slanted sides to the other all the way
    // down. Its mapping is then that of the straightened face, as a flat mapping of the face itself can't be.
    public struct FaceStraightening
    {
        // an edge that is a smaller part of the edge opposite is a point
        const float kMinEdge  = 0.01f;
        // outside the face, its sides go on until they cross
        const float kMinWidth = 0.01f;

        // at a position p: how far it is from the middle of the face, along its parallel edges: dot(across, (p, 1))
        float4 across;
        // and how wide the face is there, 1 halfway: dot(width, (p, 1))
        float4 width;
        // along its parallel edges; 1 long to make it as wide everywhere
        float3 direction;

        // the face is left as it is
        public readonly bool IsNone
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => math.all(direction == 0);
        }

        // Of the face between two parallel edges that run the same way. None when one of them is a point, or both are as
        // long: its mapping is flat as it is
        public static FaceStraightening Between(float3 fromA, float3 toA, float3 fromB, float3 toB)
        {
            return Between(fromA, toA, fromB, toB, 1, 1);
        }

        // With how long the two edges are on the texture: the face is made to narrow as much as it does there
        public static FaceStraightening Between(float3 fromA, float3 toA, float3 fromB, float3 toB, float mapA, float mapB)
        {
            float3 edgeA   = toA - fromA,       edgeB   = toB - fromB;
            float  lengthA = math.length(edgeA), lengthB = math.length(edgeB);
            if (math.min(lengthA, lengthB) <= kMinEdge * math.max(lengthA, lengthB) || math.abs(lengthA - lengthB) < 1e-5f * math.max(lengthA, lengthB))
                return default;

            var direction = (lengthA > lengthB) ? (edgeA / lengthA) : (edgeB / lengthB);
            var middle    = (fromA + toA) * 0.5f;
            var toMiddle  = ((fromB + toB) * 0.5f) - middle;
            var slant     = math.dot(toMiddle, direction);
            var upright   = toMiddle - (direction * slant);
            var heightSq  = math.lengthsq(upright);
            if (!(heightSq > 1e-10f))
                return default;

            // 0 on the first edge, 1 on the second: dot(up, p - middle)
            var up     = upright / heightSq;
            var across = direction - (slant * up);
            var halfway = (lengthA + lengthB) * 0.5f;
            var widens  = up * ((lengthB - lengthA) / halfway);
            // straightening it by a part of the way narrows it by the rest; the width stays as it is halfway
            var widthA  = lengthA / halfway;
            var wantedA = 2 * mapA / (mapA + mapB);
            var amount  = (wantedA - widthA) / (1 - widthA);
            return new FaceStraightening
            {
                across    = new float4(across, -math.dot(across, middle)),
                width     = new float4(widens, widthA - math.dot(widens, middle)),
                direction = direction * amount
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly float3 Straighten(float3 position)
        {
            var at     = new float4(position, 1);
            var offset = math.dot(across, at);
            return position + (direction * ((offset / math.max(math.dot(width, at), kMinWidth)) - offset));
        }

        // The same for the face moved by a transformation, given with its inverse
        public readonly FaceStraightening Transformed(float4x4 transformation, float4x4 inverse)
        {
            var planes = math.transpose(inverse);
            return new FaceStraightening
            {
                across    = math.mul(planes, across),
                width     = math.mul(planes, width),
                direction = math.mul(transformation, new float4(direction, 0)).xyz
            };
        }
    }
}
