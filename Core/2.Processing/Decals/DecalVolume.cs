using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core
{
    [Flags]
    internal enum DecalVolumeFlags : ushort
    {
        None         = 0,
        Perspective  = 1 << 0,
        Transparent  = 1 << 1,
        AngleLimited = 1 << 2,
        Omni         = 1 << 3,
        OmniCube     = 1 << 4,
        Fades        = 1 << 5,
        SurfaceUVs   = 1 << 6,
        HotspotBorder = 1 << 7,
        IsTransparentCut = 1 << 8
    }

    // The six planes around a decal's volume, in tree space. Their normals point inwards and are unit length, so
    // dot(plane.xyz, p) + plane.w is the distance of p inside the plane.
    internal struct DecalPlanes
    {
        public const int kCount = 6;

        public double4 p0, p1, p2, p3, p4, p5;

        public double4 this[int index]
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            readonly get
            {
                switch (index)
                {
                    case 0: return p0;
                    case 1: return p1;
                    case 2: return p2;
                    case 3: return p3;
                    case 4: return p4;
                    default: return p5;
                }
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                switch (index)
                {
                    case 0: p0 = value; break;
                    case 1: p1 = value; break;
                    case 2: p2 = value; break;
                    case 3: p3 = value; break;
                    case 4: p4 = value; break;
                    default: p5 = value; break;
                }
            }
        }
    }

    // A side of what a polygon decal covers, in tree space: the strip through one of the edges round it (ChiselDecalOutline)
    // along the decal's direction, between its near and far planes
    internal struct DecalWall
    {
        // Through the edge, along the decal's direction; its unit normal points to what is covered
        public double4 plane;
        // How far along the edge a point is, from where the edge starts: dot(along.xyz, p) + along.w, measured across the
        // decal's direction
        public double4 along;
        // How far along it the edge ends
        public double  length;
        // The edge in the decal's XY plane
        public float2  from, to;
        // Which of the decal's corners it starts and ends at: walls that meet do so at a corner both have
        public int     fromCorner, toCorner;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly double Distance(double3 point) => math.dot(plane.xyz, point) + plane.w;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly double Along(double3 point) => math.dot(along.xyz, point) + along.w;
    }

    internal static class DecalWalls
    {
        /// <summary>Whether what a polygon decal covers is under a point, along the decal's direction: a line from it
        /// crosses the edges round the shape an odd number of times. walls: the decal's own.</summary>
        public static bool Cover(NativeArray<DecalWall> walls, in double4x4 treeToDecal, double3 point)
        {
            var at     = math.mul(treeToDecal, new double4(point, 1)).xy;
            var inside = false;
            for (int w = 0; w < walls.Length; w++)
            {
                double2 from = walls[w].from, to = walls[w].to;
                if ((from.y > at.y) != (to.y > at.y) && at.x < from.x + (to.x - from.x) * ((at.y - from.y) / (to.y - from.y)))
                    inside = !inside;
            }
            return inside;
        }
    }

    // A decal made ready for the update: its volume and projection in tree space. Built when the decal is given or
    // changes (ChiselDecalStore), read by GenerateSurfaceTrianglesJob.
    internal struct DecalVolume
    {
        // A point closer to a plane than this is on it. Decal boxes are often snapped onto brush faces, and a plane
        // made from a float transformation is only this accurate at map scale.
        public const double kPlaneEpsilon = 1e-4;
        // Smaller boxes don't make a decal.
        public const double kMinSize = 1e-4;
        // How far an omni-directional decal's volume on a surface reaches either side of it
        const double kOmniSlab = 0.01;
        // A surface facing within about a degree of away from an omni-directional decal's front is behind it: the length
        // squared of the sum of the two unit directions
        const double kOmniBehind = 3e-4;

        public ulong                    entityID;
        // where the decal was in the list given to SetDecals: how decals stack
        public int                      sequence;
        public DecalVolumeFlags         flags;
        public ulong                    renderMaterial;
        public SurfaceDestinationFlags  materialFlags;
        public float                    surfaceOffset;
        public float2                   uvScale;
        public float2                   uvOffset;
        public int                      imageTurns;
        public double                   cosMaxAngle;

        // The projection, in decal space
        public double4x4                treeToDecal;
        public double3                  center;
        public double3                  size;
        public double                   focal;          // perspective: the distance from the apex to the center plane

        // Tree space
        public double3                  facingPoint;    // the box's center
        public double3                  axis;           // unit, the direction the image travels in (orthographic)
        public double3                  apex;           // perspective: where the image comes from

        // Omni-directional: the image's size, how far the decal reaches from facingPoint, and its axes (a cube's)
        public double2                  omniImage;
        public double                   omniReach;
        public double3x3                omniAxes;
        public DecalPlanes              planes;
        // The planes of the surfaces where other pieces of the decal join this one (ChiselDecalJoins), all zero for none
        public double4                  foldJoin;
        public double4                  startJoin;
        public double4                  endJoin;
        public float3                   boundsMin;
        public float3                   boundsMax;

        // The surfaces the decal is limited to, in the update's target array (none: every surface)
        public int                      targetStart;
        public int                      targetCount;

        // A polygon decal's walls, in the update's wall array, and how many corners they meet at; planes is then the box
        // round them
        public int                      wallStart;
        public int                      wallCount;
        public int                      cornerCount;

        public readonly bool IsPolygon
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return wallCount > 0; }
        }

        public readonly bool IsTransparent
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return (flags & DecalVolumeFlags.Transparent) != 0; }
        }

        public readonly bool IsPerspective
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return (flags & DecalVolumeFlags.Perspective) != 0; }
        }

        // A transparent decal with a fade distance: its pieces are a mesh of their own (ChiselDecalMeshes.FadeChunkOf)
        public readonly bool Fades
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return (flags & DecalVolumeFlags.Fades) != 0; }
        }

        // A transparent decal drawn on the part of a surface it cuts out, with that part's triangles (DecalRegion)
        public readonly bool IsTransparentCut
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return (flags & DecalVolumeFlags.IsTransparentCut) != 0; }
        }

        // an opaque decal the hotspot mapping of its surface draws a border round
        public readonly bool HasHotspotBorder
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return (flags & DecalVolumeFlags.HotspotBorder) != 0; }
        }

        public readonly bool UsesSurfaceUVs
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return (flags & DecalVolumeFlags.SurfaceUVs) != 0; }
        }

        // An omni-directional decal has no volume of its own: each surface it reaches gets one (OnSurface)
        public readonly bool IsOmni
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get { return (flags & DecalVolumeFlags.Omni) != 0; }
        }

        // False for a decal that cannot draw anything: no material, a flat box, a transformation without an inverse.
        public static bool TryCreate(in ChiselDecalInstance instance, out DecalVolume volume)
        {
            return TryCreate(instance, default, default, out volume);
        }

        // The edges round what a polygon decal covers are given separately (ChiselDecalOutline), and their walls are added
        // to walls (wallStart, wallCount)
        public static bool TryCreate(in ChiselDecalInstance instance, NativeArray<float2x2> edges, NativeList<DecalWall> walls,
                                     out DecalVolume volume)
        {
            volume = default;
            var settings = instance.settings;
            if (instance.renderMaterial == 0 ||
                (instance.destinationFlags & SurfaceDestinationFlags.Renderable) == 0)
                return false;

            var size   = math.abs((double3)settings.size);
            var center = (double3)settings.center;
            var isPolygon = settings.projection == ChiselDecalProjection.Polygon;
            if (isPolygon)
            {
                // the box round its edges
                if (!walls.IsCreated || !edges.IsCreated || edges.Length == 0)
                    return false;
                var min = new double2(double.PositiveInfinity);
                var max = new double2(double.NegativeInfinity);
                for (int e = 0; e < edges.Length; e++)
                {
                    for (int c = 0; c < 2; c++)
                    {
                        var corner = edges[e][c];
                        if (!math.all(math.isfinite(corner)))
                            return false;
                        min = math.min(min, corner);
                        max = math.max(max, corner);
                    }
                }
                center.xy = (min + max) * 0.5;
                size.xy   = max - min;
            }
            if (!math.all(math.isfinite(size)) || !math.all(size > kMinSize))
                return false;

            var decalToTree = (double4x4)instance.decalToTree;
            if (settings.projection == ChiselDecalProjection.Omni)
                return TryCreateOmni(instance, decalToTree, size, out volume);
            if (math.all(math.isfinite(settings.skew)) && math.any(settings.skew != float2.zero))
                decalToTree = math.mul(decalToTree, (double4x4)ChiselDecalSettings.SkewMatrix(settings.skew));
            if (!math.all(math.isfinite(decalToTree.c0)) || !math.all(math.isfinite(decalToTree.c1)) ||
                !math.all(math.isfinite(decalToTree.c2)) || !math.all(math.isfinite(decalToTree.c3)))
                return false;
            if (math.abs(math.determinant(decalToTree)) < 1e-12)
                return false;
            var treeToDecal = math.inverse(decalToTree);

            var halfSize    = size * 0.5;
            var perspective = settings.projection == ChiselDecalProjection.Perspective &&
                              settings.fieldOfView >= ChiselDecalSettings.kMinFieldOfView &&
                              settings.fieldOfView <= ChiselDecalSettings.kMaxFieldOfView;
            var nearZ = center.z - halfSize.z;
            var farZ  = center.z + halfSize.z;
            var slant = !isPolygon && math.all(math.isfinite(settings.endSlant)) ? (double2)settings.endSlant : double2.zero;

            var local = new DecalPlanes();
            double focal = 0, apexZ = 0, slopeX = 0, slopeY = 0;
            if (perspective)
            {
                // The image is size.xy at the center plane and comes from a point focal behind it. Each side plane
                // goes through that point: inside the left one, (x - cx) + slopeX * (z - apexZ) >= 0.
                focal  = halfSize.y / math.tan(math.radians((double)settings.fieldOfView) * 0.5);
                apexZ  = center.z - focal;
                slopeX = halfSize.x / focal;
                slopeY = halfSize.y / focal;
                nearZ  = math.max(nearZ, apexZ + focal * 1e-3);
                local.p0 = new double4( 1, 0, slopeX, -center.x - slopeX * apexZ);
                local.p1 = new double4(-1, 0, slopeX,  center.x - slopeX * apexZ);
                local.p2 = new double4( 0, 1, slopeY, -center.y - slopeY * apexZ);
                local.p3 = new double4( 0,-1, slopeY,  center.y - slopeY * apexZ);
            } else
            {
                // the ends lean by endSlant: x >= start + slant.x * y, x <= end + slant.y * y
                local.p0 = new double4( 1, -slant.x, 0, -(center.x - halfSize.x));
                local.p1 = new double4(-1,  slant.y, 0,   center.x + halfSize.x);
                local.p2 = new double4( 0, 1, 0, -(center.y - halfSize.y));
                local.p3 = new double4( 0,-1, 0,   center.y + halfSize.y);
            }
            if (farZ - nearZ <= kMinSize)
                return false;
            local.p4 = new double4(0, 0,  1, -nearZ);
            local.p5 = new double4(0, 0, -1,  farZ);

            var planeToTree = math.transpose(treeToDecal);
            if (!ToTree(planeToTree, local, out var planes))
                return false;

            // A polygon has a wall through each of its edges, what it covers to the left of the edge
            var wallStart   = walls.IsCreated ? walls.Length : 0;
            var cornerCount = 0;
            if (isPolygon && !AddWalls(edges, decalToTree, planeToTree, walls, out cornerCount))
            {
                walls.ResizeUninitialized(wallStart);
                return false;
            }

            // The corners of the near and far faces
            var boundsMin = new double3(double.PositiveInfinity);
            var boundsMax = new double3(double.NegativeInfinity);
            for (int face = 0; face < 2; face++)
            {
                var z      = face == 0 ? nearZ : farZ;
                var extent = perspective ? new double2(slopeX, slopeY) * (z - apexZ) : halfSize.xy;
                for (int corner = 0; corner < 4; corner++)
                {
                    var sign     = new double2((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1);
                    var point    = new double4(center.xy + sign * extent, z, 1);
                    // a leaning end moves its corners along x
                    if (!perspective)
                        point.x += (sign.x < 0 ? slant.x : slant.y) * point.y;
                    var treeSide = math.mul(decalToTree, point).xyz;
                    boundsMin = math.min(boundsMin, treeSide);
                    boundsMax = math.max(boundsMax, treeSide);
                }
            }

            var flags = DecalVolumeFlags.None;
            if (perspective)          flags |= DecalVolumeFlags.Perspective;
            if (settings.transparent) flags |= DecalVolumeFlags.Transparent;
            if (settings.IsTransparentCut) flags |= DecalVolumeFlags.IsTransparentCut;
            if (settings.Fades)       flags |= DecalVolumeFlags.Fades;
            if (settings.surfaceUVs)  flags |= DecalVolumeFlags.SurfaceUVs;
            if (settings.hotspotBorder) flags |= DecalVolumeFlags.HotspotBorder;
            var cosMaxAngle = -1.0;
            if (settings.maxAngle < 180.0f)
            {
                flags |= DecalVolumeFlags.AngleLimited;
                cosMaxAngle = math.cos(math.radians(math.clamp((double)settings.maxAngle, 0.0, 180.0)));
            }

            var uvScale = settings.uvScale;
            if (math.all(uvScale == float2.zero))
                uvScale = new float2(1, 1);

            volume = new DecalVolume
            {
                entityID        = instance.entityID,
                flags           = flags,
                renderMaterial  = instance.renderMaterial,
                materialFlags   = instance.destinationFlags,
                surfaceOffset   = settings.transparent && !settings.cutsSurface ? math.max(0, settings.surfaceOffset) : 0,
                uvScale         = uvScale,
                uvOffset        = settings.uvOffset,
                imageTurns      = settings.imageTurns,
                cosMaxAngle     = cosMaxAngle,

                treeToDecal     = treeToDecal,
                center          = center,
                size            = size,
                focal           = focal,

                facingPoint     = math.mul(decalToTree, new double4(center, 1)).xyz,
                axis            = math.normalizesafe(math.mul(decalToTree, new double4(0, 0, 1, 0)).xyz),
                apex            = perspective ? math.mul(decalToTree, new double4(center.xy, apexZ, 1)).xyz : double3.zero,
                planes          = planes,
                foldJoin        = JoinPlane(instance.decalToTree, instance.joins.fold,  double3.zero),
                startJoin       = JoinPlane(instance.decalToTree, instance.joins.start, new double3(center.x - halfSize.x, 0, 0)),
                endJoin         = JoinPlane(instance.decalToTree, instance.joins.end,   new double3(center.x + halfSize.x, 0, 0)),
                // a polygon takes what is this close to its corners for being on them (DecalShapeCutter)
                boundsMin       = (float3)(boundsMin - (isPolygon ? OutputMeshCleanup.kJunctionDistance : kPlaneEpsilon)),
                boundsMax       = (float3)(boundsMax + (isPolygon ? OutputMeshCleanup.kJunctionDistance : kPlaneEpsilon)),
                wallStart       = wallStart,
                wallCount       = isPolygon ? edges.Length : 0,
                cornerCount     = cornerCount
            };
            return true;
        }

        // The walls of a polygon decal's edges. False when one of them has no length, or no plane in tree space
        static bool AddWalls(NativeArray<float2x2> edges, double4x4 decalToTree, double4x4 planeToTree, NativeList<DecalWall> walls, out int cornerCount)
        {
            cornerCount = 0;
            var axis = math.normalizesafe(math.mul(decalToTree, new double4(0, 0, 1, 0)).xyz);
            if (math.all(axis == double3.zero))
                return false;
            var cornerOf = new NativeHashMap<float2, int>(edges.Length * 2, Allocator.Temp);
            try
            {
                for (int e = 0; e < edges.Length; e++)
                {
                    // -0 is 0: one corner
                    float2 from = edges[e].c0 + 0.0f, to = edges[e].c1 + 0.0f;
                    if (math.all(from == to))
                        return false;
                    var plane  = math.mul(planeToTree, EdgePlane(from, to));
                    var length = math.length(plane.xyz);
                    if (!(length > 1e-12))
                        return false;
                    plane /= length;
                    // along the edge, across the decal's direction
                    var start     = math.mul(decalToTree, new double4(from, 0, 1)).xyz;
                    var end       = math.mul(decalToTree, new double4(to, 0, 1)).xyz;
                    var direction = math.normalizesafe(math.cross(plane.xyz, axis));
                    var reach     = math.dot(direction, end - start);
                    if (reach < 0)
                    {
                        direction = -direction;
                        reach     = -reach;
                    }
                    if (!(reach > 1e-12))
                        return false;
                    if (!cornerOf.TryGetValue(from, out var fromCorner))
                        cornerOf.Add(from, fromCorner = cornerOf.Count);
                    if (!cornerOf.TryGetValue(to, out var toCorner))
                        cornerOf.Add(to, toCorner = cornerOf.Count);
                    walls.Add(new DecalWall
                    {
                        plane      = plane,
                        along      = new double4(direction, -math.dot(direction, start)),
                        length     = reach,
                        from       = from,
                        to         = to,
                        fromCorner = fromCorner,
                        toCorner   = toCorner
                    });
                }
                cornerCount = cornerOf.Count;
                return true;
            }
            finally
            {
                cornerOf.Dispose();
            }
        }

        // The plane in tree space through a point of the decal
        static double4 JoinPlane(double4x4 decalToTree, double3 normal, double3 point)
        {
            var n = math.normalizesafe(math.mul(decalToTree, new double4(normal, 0)).xyz);
            return new double4(n, -math.dot(n, math.mul(decalToTree, new double4(point, 1)).xyz));
        }

        // Whether the decal itself says where other pieces join it, and not its surfaces' edges (DecalEdgeJoins)
        public readonly bool HasJoins => math.any(foldJoin.xyz != double3.zero) || math.any(startJoin.xyz != double3.zero) ||
                                         math.any(endJoin.xyz != double3.zero);

        readonly bool IsOn(double4 join, double3 point)
        {
            return math.any(join.xyz != double3.zero) && math.abs(math.dot(join.xyz, point) + join.w) <= kPlaneEpsilon;
        }

        // the furthest a piece reaches past its surface's edge to meet the next, in offsets: edges sharper than about 28
        // degrees stay open
        const double kMaxReach = 4;

        /// <summary>From a point on a surface to where it is drawn, offset above it. Where another piece of the decal joins
        /// this one, both go to the line (or with two others, the point) their lifted surfaces meet on.</summary>
        public readonly double3 Lift(double3 point, double3 normal, double offset)
        {
            double3 first = double3.zero, second = double3.zero;
            if (IsOn(foldJoin, point))
                first = foldJoin.xyz;
            var end = IsOn(startJoin, point) ? startJoin.xyz : IsOn(endJoin, point) ? endJoin.xyz : double3.zero;
            if (math.all(first == double3.zero))
                first = end;
            else
                second = end;
            return Lift(normal, first, second, offset);
        }

        // Offset above a surface where up to two others join it (their normals, zero for none)
        public static double3 Lift(double3 normal, double3 first, double3 second, double offset)
        {
            if (math.all(first == double3.zero))
                return normal * offset;

            // the point offset above all three surfaces, unless they all but share a line
            var determinant = math.dot(normal, math.cross(first, second));
            if (math.abs(determinant) > 1e-3)
            {
                var meeting = (math.cross(first, second) + math.cross(second, normal) + math.cross(normal, first)) / determinant;
                if (math.lengthsq(meeting) <= 1 + 2 * kMaxReach * kMaxReach)
                    return meeting * offset;
            }
            // the tangent of half the angle between the two surfaces, along this one
            var facing  = math.dot(normal, first);
            var outward = first - normal * facing;
            var length  = math.length(outward);
            if (!(length > 1e-6))
                return normal * offset;
            var reach = math.min(kMaxReach, length / math.max(1e-6, 1 + facing));
            return (normal + outward * (reach / length)) * offset;
        }

        // Decal space planes in tree space: a point p in tree space is decal space treeToDecal * p, so a decal space
        // plane q becomes transpose(treeToDecal) * q
        static bool ToTree(double4x4 planeToTree, in DecalPlanes local, out DecalPlanes planes)
        {
            planes = new DecalPlanes();
            for (int i = 0; i < DecalPlanes.kCount; i++)
            {
                var plane  = math.mul(planeToTree, local[i]);
                var length = math.length(plane.xyz);
                if (!(length > 1e-12))
                    return false;
                planes[i] = plane / length;
            }
            return true;
        }

        // The plane through a and b, perpendicular to the decal's XY plane, with its inside to the left of a to b
        static double4 EdgePlane(double2 a, double2 b)
        {
            var direction = b - a;
            var normal    = new double2(-direction.y, direction.x);
            return new double4(normal, 0, -math.dot(normal, a));
        }

        static bool TryCreateOmni(in ChiselDecalInstance instance, double4x4 decalToTree, double3 size, out DecalVolume volume)
        {
            volume = default;
            var settings = instance.settings;
            var axes  = new double3x3(decalToTree.c0.xyz, decalToTree.c1.xyz, decalToTree.c2.xyz);
            var scale = new double3(math.length(axes.c0), math.length(axes.c1), math.length(axes.c2));
            if (!math.all(scale > 1e-12))
                return false;
            var image = size.xy * scale.xy;
            var reach = size.z * 0.5 * scale.z;
            var cube  = settings.reach == ChiselDecalReach.Cube;
            var point = math.mul(decalToTree, new double4((double3)settings.center, 1)).xyz;
            // a surface the decal reaches passes within it, and the image on it goes no further than its half diagonal
            var extent = (cube ? reach * math.sqrt(3.0) : reach) + math.length(image) * 0.5;

            var flags = DecalVolumeFlags.Omni;
            if (cube)                 flags |= DecalVolumeFlags.OmniCube;
            if (settings.transparent) flags |= DecalVolumeFlags.Transparent;
            if (settings.IsTransparentCut) flags |= DecalVolumeFlags.IsTransparentCut;
            if (settings.Fades)       flags |= DecalVolumeFlags.Fades;
            if (settings.surfaceUVs)  flags |= DecalVolumeFlags.SurfaceUVs;
            var uvScale = settings.uvScale;
            if (math.all(uvScale == float2.zero))
                uvScale = new float2(1, 1);

            volume = new DecalVolume
            {
                entityID        = instance.entityID,
                flags           = flags,
                renderMaterial  = instance.renderMaterial,
                materialFlags   = instance.destinationFlags,
                surfaceOffset   = settings.transparent && !settings.cutsSurface ? math.max(0, settings.surfaceOffset) : 0,
                uvScale         = uvScale,
                uvOffset        = settings.uvOffset,
                imageTurns      = settings.imageTurns,
                cosMaxAngle     = -1,
                facingPoint     = point,
                omniImage       = image,
                omniReach       = reach,
                omniAxes        = new double3x3(axes.c0 / scale.x, axes.c1 / scale.y, axes.c2 / scale.z),
                boundsMin       = (float3)(point - extent - kPlaneEpsilon),
                boundsMax       = (float3)(point + extent + kPlaneEpsilon)
            };
            return true;
        }

        // Whether an omni-directional decal reaches a surface on this plane (tree space, unit normal on its visible side):
        // the center is in front of it, and the plane passes through the sphere or cube
        public readonly bool Reaches(double4 plane)
        {
            var distance = math.dot(plane.xyz, facingPoint) + plane.w;
            if (distance < -kPlaneEpsilon)
                return false;
            var reach = omniReach;
            if ((flags & DecalVolumeFlags.OmniCube) != 0)
                reach *= math.csum(math.abs(math.mul(math.transpose(omniAxes), plane.xyz)));
            return distance <= reach + kPlaneEpsilon;
        }

        // An omni-directional decal on one surface: an orthographic decal laid flat on it, its image round the point of
        // the surface's plane nearest the center. Its right and up are the decal's, turned the shortest way from facing the
        // decal to facing as the surface does; on one facing the other way, half way round the decal's up
        public readonly DecalVolume OnSurface(double3 normal, double3 pointOnPlane)
        {
            var n = math.normalizesafe(normal);
            var origin = facingPoint - n * math.dot(n, facingPoint - pointOnPlane);
            var facing = math.normalizesafe(math.cross(omniAxes.c1, omniAxes.c0));
            if (math.dot(facing, omniAxes.c2) > 0)
                facing = -facing;   // mirrored
            var halfway = facing + n;
            var u = omniAxes.c0;
            var v = omniAxes.c1;
            var amount = math.lengthsq(halfway);
            if (amount > kOmniBehind)
            {
                // both are across facing, so this is all that's left of the turn
                u -= halfway * (2 * math.dot(n, u) / amount);
                v -= halfway * (2 * math.dot(n, v) / amount);
            } else
                u = -u;
            // at right angles on the surface, however the decal is sheared
            var mirrored = math.dot(math.cross(u, n), v) < 0;
            v = math.normalize(v - n * math.dot(v, n));
            u = math.cross(n, v);
            if (mirrored)
                u = -u;

            var half = omniImage * 0.5;
            var surface = this;
            surface.flags      &= ~(DecalVolumeFlags.Omni | DecalVolumeFlags.OmniCube | DecalVolumeFlags.Perspective | DecalVolumeFlags.AngleLimited);
            surface.treeToDecal = math.inverse(new double4x4(new double4(u, 0), new double4(v, 0), new double4(-n, 0), new double4(origin, 1)));
            surface.center      = double3.zero;
            surface.size        = new double3(omniImage, kOmniSlab * 2);
            surface.focal       = 0;
            surface.facingPoint = origin + n;
            surface.axis        = -n;
            surface.apex        = double3.zero;
            var planes = new DecalPlanes();
            planes[0] = new double4( u, -math.dot(u, origin) + half.x);
            planes[1] = new double4(-u,  math.dot(u, origin) + half.x);
            planes[2] = new double4( v, -math.dot(v, origin) + half.y);
            planes[3] = new double4(-v,  math.dot(v, origin) + half.y);
            planes[4] = new double4( n, -math.dot(n, origin) + kOmniSlab);
            planes[5] = new double4(-n,  math.dot(n, origin) + kOmniSlab);
            surface.planes = planes;
            var extent = math.abs(u) * half.x + math.abs(v) * half.y + math.abs(n) * kOmniSlab;
            surface.boundsMin = (float3)(origin - extent - kPlaneEpsilon);
            surface.boundsMax = (float3)(origin + extent + kPlaneEpsilon);
            return surface;
        }

        // Whether the decal may draw on a surface of a brush: always, unless it has targets and none of them is it
        public readonly bool Targets(Unity.Collections.NativeArray<ChiselDecalTarget> targets, ulong brushEntityID, int surfaceIndex)
        {
            if (targetCount <= 0)
                return true;
            for (int i = 0; i < targetCount; i++)
            {
                if (targets[targetStart + i].Matches(brushEntityID, surfaceIndex))
                    return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly double Distance(int plane, double3 point)
        {
            var p = planes[plane];
            return math.dot(p.xyz, point) + p.w;
        }

        public readonly bool Contains(double3 point)
        {
            for (int i = 0; i < DecalPlanes.kCount; i++)
            {
                if (Distance(i, point) < -kPlaneEpsilon)
                    return false;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool Overlaps(float3 min, float3 max)
        {
            return math.all(max >= boundsMin) && math.all(min <= boundsMax);
        }

        // Whether all of the points are outside one of the planes, which means none of what they span is inside.
        public readonly bool AllOutsideOnePlane(double3 a, double3 b, double3 c)
        {
            for (int i = 0; i < DecalPlanes.kCount; i++)
            {
                if (Distance(i, a) < -kPlaneEpsilon &&
                    Distance(i, b) < -kPlaneEpsilon &&
                    Distance(i, c) < -kPlaneEpsilon)
                    return true;
            }
            return false;
        }

        // Where on the image a point lands: (0,0) at the image's lower left, (1,1) at its upper right.
        public readonly double2 ProjectImage(double3 treePosition)
        {
            var local  = math.mul(treeToDecal, new double4(treePosition, 1)).xyz;
            var offset = local.xy - center.xy;
            if (IsPerspective)
            {
                var depth = local.z - (center.z - focal);
                if (depth > 1e-12)
                    offset *= focal / depth;
            }
            return new double2(0.5 + offset.x / size.x, 0.5 + offset.y / size.y);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly float2 ProjectUV(double3 treePosition)
        {
            return uvOffset + uvScale * ChiselDecalSettings.TurnImage((float2)ProjectImage(treePosition), imageTurns);
        }

        // Whether a surface in the volume takes this decal. surfaceNormal is the unit normal of its visible side, and
        // surfacePoint a point on it. Every surface does, whichever way it faces, unless the decal has a max angle.
        public readonly bool Accepts(double3 surfaceNormal, double3 surfacePoint)
        {
            if ((flags & DecalVolumeFlags.AngleLimited) != 0)
            {
                var towardProjector = IsPerspective ? math.normalizesafe(apex - surfacePoint) : -axis;
                if (math.dot(surfaceNormal, towardProjector) < cosMaxAngle)
                    return false;
            }
            return true;
        }

        public readonly SurfaceDestinationFlags GetDestinationFlags(SurfaceDestinationFlags surfaceFlags)
        {
            const SurfaceDestinationFlags kRendered = SurfaceDestinationFlags.Renderable | SurfaceDestinationFlags.ShadowReceiving;
            // never Collidable: the collider keeps the uncut surface (GenerateSurfaceTrianglesJob.FinishSurface)
            const SurfaceDestinationFlags kFromSurface     = SurfaceDestinationFlags.ShadowCasting |
                                                     SurfaceDestinationFlags.ExcludedFromGlobalIllumination;
            var rendered = surfaceFlags & materialFlags & kRendered;
            if ((rendered & SurfaceDestinationFlags.Renderable) == 0)
                return SurfaceDestinationFlags.None;
            if (IsTransparent)
                return rendered.Normalize();
            return (rendered | (surfaceFlags & kFromSurface)).Normalize();
        }
    }
}
