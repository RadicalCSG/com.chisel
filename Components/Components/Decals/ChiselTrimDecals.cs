using System.Collections.Generic;
using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>
    /// A trim decal lies on the edge where two surfaces meet (surface A and B), its image split along its center line: the
    /// lower half on A, the upper half on B, each laid flat on its own surface (Documentation~/Design/Decals.md). Each half
    /// is an orthographic box decal in the surface's plane, one side on the edge, drawn on every surface in its range.
    /// </summary>
    public static class ChiselTrimDecals
    {
        /// <summary>The second half's entity id: the decal's, with this bit (a decal is one entity per id)</summary>
        public const ulong kSecondHalf = 1ul << 62;
        // a trim sheet's image is a piece of its own along the edge for every image: its number in these bits
        const int   kPieceShift = 50;
        const ulong kPieceMask  = 0xFFFul << kPieceShift;
        const int   kMaxPieces  = (int)(kPieceMask >> kPieceShift) + 1;

        /// <summary>The entity id of a decal's piece (a tile, an image along a trim's edge): the decal's, with its number</summary>
        public static ulong PieceEntityID(ulong entityID, int piece) => entityID | ((ulong)piece << kPieceShift);

        /// <summary>How many pieces a decal can be</summary>
        public const int MaxPieces = kMaxPieces;

        /// <summary>The decal an entity id of a decal's piece belongs to</summary>
        public static ulong DecalEntityID(ulong entityID) => entityID & ~(kSecondHalf | kPieceMask);

        // how far the boxes reach either side of their surface
        const float kMargin = 0.01f;
        const float kEpsilon = 1e-4f;

        public struct Half
        {
            public ChiselDecalInstance decal;
            // none: like a box decal, a half draws on every surface in its range that faces it
            public ChiselDecalTarget[] targets;
        }

        // A surface of a brush, in the tree's space: its plane (unit normal, distance) and its outline
        struct Face
        {
            public float3 normal;
            public float  distance;
            public float3 centroid;
            public List<float3> outline;
        }

        /// <summary>
        /// A trim decal's pieces, in the space of the model its first surface is in (the model is returned too). Its targets
        /// are pairs of surfaces, an edge each, in order: a chain round corners. Per edge its two halves, or for an image in
        /// a trim sheet both halves of every image along it (A, B, A, B...). edgeFrom and edgeTo are the first edge's stretch.
        /// False when a pair isn't in the model, doesn't meet in a line, or shares no stretch of it.
        /// </summary>
        public static bool TryDescribe(ChiselDecalComponent decal, ulong entityID, ulong renderMaterial, SurfaceDestinationFlags destinationFlags,
                                       out ChiselModelComponent model, List<Half> halves, out float3 edgeFrom, out float3 edgeTo)
        {
            var lookup = new ChiselGeneratorParts.Lookup();
            halves.Clear();
            edgeFrom = edgeTo = float3.zero;
            model = null;
            var targets = new List<ChiselDecalSurfaceTarget>();
            var pairs   = new List<int>();
            EveryPart(decal.Targets, targets, pairs, lookup);
            var edgeCount = targets.Count / 2;
            if (edgeCount < 1)
                return false;
            var settings = decal.Settings;
            var size = math.abs((float3)settings.size);
            if (!HasSize(size))
                return false;
            var fill = decal.TrimFill;
            // one image is on the first edge only
            if (fill == ChiselTrimFill.Single)
                edgeCount = 1;

            var found = new List<ChainEdge>(edgeCount);
            var foundPairs = new List<int>(edgeCount);
            for (int i = 0; i < edgeCount; i++)
            {
                // the edge it was given; without one, the first edge nearest to the decal, the others to the edge before them
                var reference = i == 0 ? (float3)decal.transform.position
                                       : (float3)model.transform.localToWorldMatrix.MultiplyPoint3x4(found[^1].start + found[^1].direction * found[^1].length);
                var useGuide = i == 0 && decal.hasTrimLine;
                var edgeIndex = decal.TrimEdgeOf(pairs[i], out var edgeOnSecond);
                if (!TryEdge(targets[i * 2], targets[i * 2 + 1], edgeIndex, edgeOnSecond, reference, useGuide, decal.trimLinePoint, decal.trimLineDirection, out var edgeModel, out var edge, lookup) ||
                    (model != null && edgeModel != model))
                {
                    // a copy on another brush of a part that hasn't the edge is left out
                    if (i > 0 && pairs[i] == pairs[i - 1])
                        continue;
                    return false;
                }
                // a copy on faces the CSG doesn't draw (inside another brush) is left out
                if (found.Count > 0 && pairs[i] == pairs[0] &&
                    (!Drawn(edgeModel, targets[i * 2]) || !Drawn(edgeModel, targets[i * 2 + 1])))
                    continue;
                found.Add(edge);
                foundPairs.Add(i);
                model = edgeModel;
                if (i == 0)
                {
                    var toWorld = model.transform.localToWorldMatrix;
                    decal.hasTrimLine       = true;
                    decal.trimLinePoint     = toWorld.MultiplyPoint3x4(edge.start);
                    decal.trimLineDirection = toWorld.MultiplyVector(edge.direction).normalized;
                }
            }
            // an edge on the line of an earlier one that overlaps it is that edge again (the same surface's edge picked on
            // both brushes beside it): its halves would draw over the earlier ones
            var pairOf = new List<int>(found.Count);
            var unique = new List<ChainEdge>(found.Count);
            for (int i = 0; i < found.Count; i++)
            {
                var edge = found[i];
                if (unique.Exists(earlier => Overlaps(earlier, edge)))
                    continue;
                unique.Add(edge);
                pairOf.Add(foundPairs[i]);
            }
            var own = AlongTheChain(unique, pairOf);
            ChainEdge[] edges;
            edges = unique.ToArray();
            edgeCount = edges.Length;
            if (fill == ChiselTrimFill.Single)
                PlaceSingle(decal, model, size.x, ref edges[own]);
            Orient(edges);
            JoinCorners(edges, math.max(size.x, size.y));
            edgeFrom = edges[own].start;
            edgeTo   = edges[own].start + edges[own].direction * edges[own].length;

            for (int i = 0; i < edgeCount; i++)
            {
                if (!FoldsAway(edges[i]))
                    continue;
                edges[i].joinsA.fold = edges[i].faceB.normal;
                edges[i].joinsB.fold = edges[i].faceA.normal;
            }

            // where two edges meet on a surface they share, its pieces are cut where the corner is halved
            // (a chain that closes on itself has a corner between its last edge and its first too)
            for (int i = 0; i < edgeCount && edgeCount > 1; i++)
            {
                var n = (i + 1) % edgeCount;
                if (n == 0 && edgeCount < 3)
                    break;
                if (math.distance(edges[i].start + edges[i].direction * edges[i].length, edges[n].start) > kMargin)
                    continue;
                // a half meets the next edge's half in its plane (on one surface, or surfaces of brushes side by side) on
                // the same side of the chain, left or right of the way it runs: with all four halves in one plane (a seam
                // on a floor), not the one across the line from it
                for (int h = 0; h < 2; h++)
                {
                    var face = h == 0 ? edges[i].faceA : edges[i].faceB;
                    var side = IsLeft(edges[i], h);
                    Join(ref edges[i], h, ref edges[n], IsLeft(edges[n], 0) == side ? 0 : 1);
                    var meets = -1;
                    for (int k = 0; k < 2 && meets < 0; k++)
                    {
                        var nextFace = k == 0 ? edges[n].faceA : edges[n].faceB;
                        if (InOnePlane(face, nextFace) && IsLeft(edges[n], k) == side)
                            meets = k;
                    }
                    if (meets >= 0)
                    {
                        Miter(ref edges[i], h, ref edges[n], meets);
                        continue;
                    }
                    // a surface turning on into the next edge's (the faces of a rail round a spiral): cut where they meet
                    var best = kTurningOn;
                    for (int k = 0; k < 2; k++)
                    {
                        var nextFace = k == 0 ? edges[n].faceA : edges[n].faceB;
                        var facing = math.dot(face.normal, nextFace.normal);
                        if (facing > best)
                        {
                            best  = facing;
                            meets = k;
                        }
                    }
                    if (meets >= 0)
                        Fold(ref edges[i], h, ref edges[n], meets);
                }
            }

            var total = 0.0f;
            foreach (var edge in edges)
                total += edge.length;
            // the image along the chain: images per meter, and where each edge starts in images
            var perMeter = fill switch
            {
                ChiselTrimFill.Repeat => 1 / size.x,
                ChiselTrimFill.Fit    => math.max(1, math.round(total / size.x)) / total,
                _                     => 1 / total
            };
            if (fill == ChiselTrimFill.Single)
                perMeter = 1 / edges[0].length;

            var rect  = decal.ImageRect;
            var sheet = rect != ChiselDecalComponent.kWholeTexture;
            // scaled or moved, a tile would show the ones beside it
            if (sheet)
            {
                settings.uvScale  = new float2(1);
                settings.uvOffset = float2.zero;
            }
            var piece = 0;
            var along = 0.0f;
            // seen from the first surface, with the image's top toward the edge, the image reads along the chain only
            // when it runs left to right; otherwise it runs from the far end (both halves, every edge alike)
            var backwards = math.dot(math.cross(edges[0].direction, -edges[0].acrossA), edges[0].faceA.normal) > 0;
            var uEnd = sheet ? 1 : total * perMeter;
            for (int i = 0; i < edgeCount; i++)
            {
                ref var edge = ref edges[i];
                // the whole texture repeats by wrapping; an image in a trim sheet can't, so it is a piece for every image
                int pieces = 1;
                float pieceLength = edge.length;
                if (sheet && fill != ChiselTrimFill.Stretch && fill != ChiselTrimFill.Single)
                {
                    pieceLength = 1 / perMeter;
                    pieces = (int)math.ceil(edge.length / pieceLength - kEpsilon);
                }
                if (pieces < 1 || piece + pieces > kMaxPieces)
                    return false;
                for (int p = 0; p < pieces; p++, piece++)
                {
                    var offset = p * pieceLength;
                    var span   = math.min(pieceLength, edge.length - offset);
                    var shown  = span * perMeter;
                    // a trim sheet's image starts again on every edge; the whole texture runs on round the corners
                    var uStart = sheet ? 0 : (along + offset) * perMeter;
                    var id     = entityID | ((ulong)piece << kPieceShift);
                    var pieceStart = edge.start + edge.direction * offset;
                    var first  = p == 0;
                    var last   = p == pieces - 1;
                    if (backwards)
                    {
                        uStart = uEnd - uStart;
                        shown  = -shown;
                    }
                    halves.Add(MakeHalf(edge.faceA, edge.acrossA, targets[pairOf[i] * 2],     pieceStart, edge.direction, span, uStart, shown,
                                        first ? edge.slantStartA : 0, last ? edge.slantEndA : 0, JoinsOf(edge.joinsA, first, last), rect, settings, id,               renderMaterial, destinationFlags, lower: true));
                    halves.Add(MakeHalf(edge.faceB, edge.acrossB, targets[pairOf[i] * 2 + 1], pieceStart, edge.direction, span, uStart, shown,
                                        first ? edge.slantStartB : 0, last ? edge.slantEndB : 0, JoinsOf(edge.joinsB, first, last), rect, settings, id | kSecondHalf, renderMaterial, destinationFlags, lower: decal.TrimMirror));
                }
                along += edge.length;
            }
            return true;
        }


        // The pairs of targets with a pair on every brush of a part (all) in its place, one after another along the chain,
        // and for each the pair it came from. The other target of the pair goes along when it is of the same generator
        // and has as many brushes of its role.
        /// <summary>A trim's pairs of targets with those on every brush of a part spelled out, its own first</summary>
        public static void PairsOnEveryPart(IReadOnlyList<ChiselDecalSurfaceTarget> trimTargets, List<ChiselDecalSurfaceTarget> targets)
        {
            targets.Clear();
            EveryPart(trimTargets, targets, new List<int>(), new ChiselGeneratorParts.Lookup());
        }

        static void EveryPart(IReadOnlyList<ChiselDecalSurfaceTarget> trimTargets, List<ChiselDecalSurfaceTarget> targets, List<int> pairs, ChiselGeneratorParts.Lookup lookup)
        {
            for (int p = 0; p < trimTargets.Count / 2; p++)
            {
                var a = trimTargets[p * 2];
                var b = trimTargets[p * 2 + 1];
                var everyA = a.part.valid && a.part.all;
                var everyB = b.part.valid && b.part.all;
                if (!everyA && !everyB)
                {
                    targets.Add(a); targets.Add(b); pairs.Add(p);
                    continue;
                }
                var every     = everyA ? a : b;
                var other     = everyA ? b : a;
                var generator = every.brush as ChiselGeneratorComponent;
                var count     = ChiselGeneratorParts.CountOf(generator, every.part.role, lookup);
                var ownPlace  = ChiselGeneratorParts.PlaceOf(every.part, count);
                // the other surface of the edge keeps its distance from it: the next step's top stays the next step's
                var otherAlong = other.part.valid && other.brush == every.brush;
                var otherCount = otherAlong ? ChiselGeneratorParts.CountOf(generator, other.part.role, lookup) : 0;
                var otherPlace = otherAlong ? ChiselGeneratorParts.PlaceOf(other.part, otherCount) : -1;
                if (ownPlace < 0)
                    continue;
                var placed = 0;
                for (int place = 0; place < count; place++)
                {
                    var one = every;
                    one.part = ChiselGeneratorParts.AtPlace(every.part, place);
                    var across = other;
                    if (otherAlong && otherPlace >= 0)
                    {
                        var acrossPlace = otherPlace + place - ownPlace;
                        if (acrossPlace < 0 || acrossPlace >= otherCount)
                            continue;
                        across.part = ChiselGeneratorParts.AtPlace(other.part, acrossPlace);
                    }
                    // its own edge first: the chain's first edge is the one the decal sits on and keeps to
                    var at = place == ownPlace ? pairs.Count - placed : pairs.Count;
                    targets.Insert(at * 2, everyA ? one : across);
                    targets.Insert(at * 2 + 1, everyA ? across : one);
                    pairs.Insert(at, p);
                    placed++;
                }
            }
        }

        // One edge of a trim: its surfaces, the stretch both reach, and per half the direction into its surface and how its
        // ends lean (x per y in the half's box, 0: square; a corner's miter)
        struct ChainEdge
        {
            public Face   faceA, faceB;
            public float3 start, direction;
            public float  length;
            public float3 acrossA, acrossB;
            public float  slantStartA, slantEndA, slantStartB, slantEndB;
            // in the space of the tree
            public ChiselDecalJoins joinsA, joinsB;
        }

        /// <summary>Whether a trim of this size has an image: a length along its edge and a height across it (its depth
        /// comes from its height)</summary>
        public static bool HasSize(float3 size)
        {
            size = math.abs(size);
            return size.x > kEpsilon && size.y > kEpsilon;
        }

        /// <summary>
        /// The first edge a trim decal's targets lie on, as <see cref="TryDescribe"/> finds it, whatever the decal's size
        /// or material: in the space of the returned model. False when its first pair isn't in a model or shares no edge.
        /// </summary>
        public static bool TryFindEdge(ChiselDecalComponent decal, out ChiselModelComponent model, out float3 edgeFrom, out float3 edgeTo)
        {
            edgeFrom = edgeTo = float3.zero;
            model = null;
            var lookup  = new ChiselGeneratorParts.Lookup();
            var targets = new List<ChiselDecalSurfaceTarget>();
            var pairs   = new List<int>();
            EveryPart(decal.Targets, targets, pairs, lookup);
            if (targets.Count < 2)
                return false;
            var edgeIndex = decal.TrimEdgeOf(pairs[0], out var edgeOnSecond);
            if (!TryEdge(targets[0], targets[1], edgeIndex, edgeOnSecond, decal.transform.position, decal.hasTrimLine, decal.trimLinePoint,
                         decal.trimLineDirection, out model, out var edge, lookup))
                return false;
            edgeFrom = edge.start;
            edgeTo   = edge.start + edge.direction * edge.length;
            return true;
        }

        static bool TryEdge(ChiselDecalSurfaceTarget a, ChiselDecalSurfaceTarget b, int edgeIndex, bool edgeOfB, float3 worldReference, bool useGuide,
                            float3 worldGuidePoint, float3 worldGuideDirection, out ChiselModelComponent model, out ChainEdge edge, ChiselGeneratorParts.Lookup lookup = null)
        {
            edge = default;
            model = null;
            if (!TryFace(a, out var modelA, out var faceA, lookup) || !TryFace(b, out var modelB, out var faceB, lookup) || modelA != modelB)
                return false;
            model = modelA;

            var toModel   = model.transform.worldToLocalMatrix;
            var reference = (float3)toModel.MultiplyPoint3x4(worldReference);
            var guide     = new GuideLine { enabled = useGuide, point = toModel.MultiplyPoint3x4(worldGuidePoint), direction = math.normalizesafe((float3)toModel.MultiplyVector(worldGuideDirection)) };
            float3 point, direction;
            var owner = edgeOfB ? faceB : faceA;
            if (edgeIndex >= 0 && edgeIndex < owner.outline.Count)
            {
                // the edge it was given
                point = owner.outline[edgeIndex];
                direction = owner.outline[(edgeIndex + 1) % owner.outline.Count] - point;
                if (math.lengthsq(direction) < kEpsilon * kEpsilon)
                    return false;
                direction = math.normalize(direction);
            } else if (!LineOf(faceA, faceB, reference, guide, out point, out direction, out _))
                return false;

            // where both surfaces reach it; when only one of them has an edge on the line (a wall standing on a floor),
            // that whole edge, as the floor beside it may be another brush
            float fromA = float.NegativeInfinity, toA = float.PositiveInfinity, fromB = float.NegativeInfinity, toB = float.PositiveInfinity;
            if (!Clip(faceA, point, direction, ref fromA, ref toA) || !Clip(faceB, point, direction, ref fromB, ref toB) ||
                math.min(toA, toB) - math.max(fromA, fromB) <= kEpsilon)
                return false;
            var edgeOnA = HasEdgeOn(faceA, point, direction);
            var edgeOnB = HasEdgeOn(faceB, point, direction);
            float from, to;
            if (edgeOnA && !edgeOnB)      { from = fromA; to = toA; }
            else if (edgeOnB && !edgeOnA) { from = fromB; to = toB; }
            else                          { from = math.max(fromA, fromB); to = math.min(toA, toB); }
            var start = point + direction * from;
            edge = new ChainEdge
            {
                faceA     = faceA,
                faceB     = faceB,
                start     = start,
                direction = direction,
                length    = to - from,
                acrossA   = Across(faceA, faceB, start, direction),
                acrossB   = Across(faceB, faceA, start, direction)
            };
            return true;
        }

        // One image round the decal's position on the edge (kept on the edge), its whole length near the ends
        static void PlaceSingle(ChiselDecalComponent decal, ChiselModelComponent model, float imageLength, ref ChainEdge edge)
        {
            if (imageLength >= edge.length)
                return;
            var position = (float3)model.transform.worldToLocalMatrix.MultiplyPoint3x4(decal.transform.position);
            var at   = math.clamp(math.dot(position - edge.start, edge.direction), 0, edge.length);
            var from = math.clamp(at - imageLength * 0.5f, 0, edge.length - imageLength);
            edge.start += edge.direction * from;
            edge.length = imageLength;
        }

        // Whether the edge lies on the line of the other and overlaps it
        static bool Overlaps(in ChainEdge other, in ChainEdge edge)
        {
            var end = edge.start + edge.direction * edge.length;
            if (math.length(math.cross(edge.start - other.start, other.direction)) >= kMargin ||
                math.length(math.cross(end - other.start, other.direction)) >= kMargin)
                return false;
            var t0 = math.dot(edge.start - other.start, other.direction);
            var t1 = math.dot(end - other.start, other.direction);
            return math.min(other.length, math.max(t0, t1)) - math.max(0, math.min(t0, t1)) > kMargin;
        }

        // Edges that run past a corner (the surfaces of brushes overlapping there, however far) or stop short of it (by
        // no more than reach) end where their lines cross
        static void JoinCorners(ChainEdge[] edges, float reach)
        {
            var count = edges.Length;
            for (int i = 0; i < count && count > 1; i++)
            {
                var n = (i + 1) % count;
                if (n == 0 && count < 3)
                    break;
                ref var edge = ref edges[i];
                ref var next = ref edges[n];
                // the closest points of the two lines: edge.start + s along it, next.start + t along the next
                var along = math.dot(edge.direction, next.direction);
                var denominator = 1 - along * along;
                if (denominator < 1e-6f)
                    continue;
                var offset = edge.start - next.start;
                var d = math.dot(edge.direction, offset);
                var e = math.dot(next.direction, offset);
                var s = (along * e - d) / denominator;
                var t = (e - along * d) / denominator;
                if (math.distance(edge.start + edge.direction * s, next.start + next.direction * t) > kMargin)
                    continue;
                if (s <= kMargin || s > edge.length + reach || t < -reach || t >= next.length - kMargin)
                    continue;
                edge.length  = s;
                next.start  += next.direction * t;
                next.length -= t;
            }
        }

        // Each edge running on from the one before it: its start at the end it shares with its neighbor
        static void Orient(ChainEdge[] edges)
        {
            for (int i = 0; i < edges.Length; i++)
            {
                ref var edge = ref edges[i];
                var end = edge.start + edge.direction * edge.length;
                bool flip;
                if (i > 0)
                {
                    var previous = edges[i - 1].start + edges[i - 1].direction * edges[i - 1].length;
                    flip = math.distance(end, previous) < math.distance(edge.start, previous);
                } else if (edges.Length > 1)
                {
                    var next = edges[1];
                    var nextEnd = next.start + next.direction * next.length;
                    var toNext   = math.min(math.distance(end, next.start), math.distance(end, nextEnd));
                    var fromNext = math.min(math.distance(edge.start, next.start), math.distance(edge.start, nextEnd));
                    flip = fromNext < toNext;
                } else
                    flip = false;
                if (!flip)
                    continue;
                edge.start     = end;
                edge.direction = -edge.direction;
            }
        }

        // Which side of the chain a half is on, seen from in front of its surface
        static bool IsLeft(in ChainEdge edge, int h)
        {
            return math.dot(math.cross(edge.direction, h == 0 ? edge.acrossA : edge.acrossB), h == 0 ? edge.faceA.normal : edge.faceB.normal) > 0;
        }

        // Whether an edge's two surfaces turn away from each other: lifted off them its halves would move apart. Facing each
        // other, they run into each other
        static bool FoldsAway(in ChainEdge edge) => math.dot(edge.faceB.normal, edge.acrossA) < -kEpsilon;

        // Where an edge's half h ends at a corner and the next one's half k, on the same side of the chain, starts
        static void Join(ref ChainEdge edge, int h, ref ChainEdge next, int k)
        {
            var normal     = h == 0 ? edge.faceA.normal : edge.faceB.normal;
            var nextNormal = k == 0 ? next.faceA.normal : next.faceB.normal;
            float3 end = float3.zero, start = float3.zero;
            if (math.dot(normal, nextNormal) > kNearlyParallel)
            {
                // on one surface both also meet the other halves there
                if (FoldsAway(next)) end   = k == 0 ? next.faceB.normal : next.faceA.normal;
                if (FoldsAway(edge)) start = h == 0 ? edge.faceB.normal : edge.faceA.normal;
            } else
            if (math.dot(nextNormal, edge.direction) > kEpsilon)
            {
                end   = nextNormal;
                start = normal;
            }
            if (h == 0) edge.joinsA.end   = end;   else edge.joinsB.end   = end;
            if (k == 0) next.joinsA.start = start; else next.joinsB.start = start;
        }

        // a piece along the edge meets the next edges only at the edge's own ends
        static ChiselDecalJoins JoinsOf(ChiselDecalJoins joins, bool first, bool last)
        {
            if (!first) joins.start = float3.zero;
            if (!last)  joins.end   = float3.zero;
            return joins;
        }

        // The ends of two halves that meet at a corner on one surface (this edge's half h ends there, the next one's half k
        // starts there), cut along the line halving the corner; halves on two surfaces meet on their own edge, square
        static void Miter(ref ChainEdge edge, int h, ref ChainEdge next, int k)
        {
            var across     = h == 0 ? edge.acrossA : edge.acrossB;
            var nextAcross = k == 0 ? next.acrossA : next.acrossB;
            var cut = across + nextAcross;
            if (math.lengthsq(cut) < kEpsilon * kEpsilon)
                return;
            cut = math.normalize(cut);
            var y     = math.dot(cut, across);
            var nextY = math.dot(cut, nextAcross);
            if (math.abs(y) < kEpsilon || math.abs(nextY) < kEpsilon)
                return;
            var slantEnd       = math.dot(cut, edge.direction) / y;
            var nextSlantStart = math.dot(cut, next.direction) / nextY;
            if (h == 0) edge.slantEndA = slantEnd; else edge.slantEndB = slantEnd;
            if (k == 0) next.slantStartA = nextSlantStart; else next.slantStartB = nextSlantStart;
        }

        // how alike two faces' directions are, at least, for one to turn on into the other
        const float kTurningOn = 0.1f;
        // the sine of the angle between two faces below which they count as one plane where they meet
        const float kNearlyFlat = 0.05f;
        // the most an end may lean, along the edge per unit across it
        const float kMaxSlant = 4f;

        // The ends of two halves on faces that turn into each other at a corner, cut along the line the two faces meet on
        static void Fold(ref ChainEdge edge, int h, ref ChainEdge next, int k)
        {
            var face     = h == 0 ? edge.faceA : edge.faceB;
            var nextFace = k == 0 ? next.faceA : next.faceB;
            var line = math.cross(face.normal, nextFace.normal);
            // faces all but in one plane meet on a line that is barely defined: the corner is halved as on one face
            if (math.lengthsq(line) < kNearlyFlat * kNearlyFlat)
            {
                Miter(ref edge, h, ref next, k);
                return;
            }
            line = math.normalize(line);
            var across     = h == 0 ? edge.acrossA : edge.acrossB;
            var nextAcross = k == 0 ? next.acrossA : next.acrossB;
            var y     = math.dot(line, across);
            var nextY = math.dot(line, nextAcross);
            if (math.abs(y) < kEpsilon || math.abs(nextY) < kEpsilon)
                return;
            var slantEnd       = math.dot(line, edge.direction) / y;
            var nextSlantStart = math.dot(line, next.direction) / nextY;
            // a cut lying almost along the edge is no corner of the two (their faces fold the other way round it)
            if (math.abs(slantEnd) > kMaxSlant || math.abs(nextSlantStart) > kMaxSlant)
                return;
            if (h == 0) edge.slantEndA = slantEnd; else edge.slantEndB = slantEnd;
            if (k == 0) next.slantStartA = nextSlantStart; else next.slantStartB = nextSlantStart;
        }

        // The edges in the order they run on into each other: a part's copies are found in the part's order, which needn't
        // be along the chain. Edges joining none are kept after the chain. Returns where the decal's own edge (first) is now
        static int AlongTheChain(List<ChainEdge> edges, List<int> pairOf)
        {
            if (edges.Count < 3)
                return 0;
            float3 EndOf(ChainEdge e) => e.start + e.direction * e.length;
            float Gap(ChainEdge a, ChainEdge b) =>
                math.min(math.min(math.distance(a.start, b.start), math.distance(a.start, EndOf(b))),
                         math.min(math.distance(EndOf(a), b.start), math.distance(EndOf(a), EndOf(b))));
            const float kJoined = 0.01f;

            var left  = new List<int>();
            for (int i = 1; i < edges.Count; i++)
                left.Add(i);
            // grow the chain from both ends of the first edge
            var chain = new List<int> { 0 };
            for (var grew = true; grew && left.Count > 0;)
            {
                grew = false;
                for (int j = 0; j < left.Count; j++)
                {
                    var candidate = edges[left[j]];
                    if (Gap(edges[chain[^1]], candidate) < kJoined && (chain.Count == 1 || Gap(edges[chain[^2]], candidate) >= kJoined))
                    {
                        chain.Add(left[j]); left.RemoveAt(j); grew = true; break;
                    }
                    if (chain.Count > 1 && Gap(edges[chain[0]], candidate) < kJoined && Gap(edges[chain[1]], candidate) >= kJoined)
                    {
                        chain.Insert(0, left[j]); left.RemoveAt(j); grew = true; break;
                    }
                }
            }
            chain.AddRange(left);
            var ordered      = new List<ChainEdge>(edges.Count);
            var orderedPairs = new List<int>(edges.Count);
            foreach (var i in chain)
            {
                ordered.Add(edges[i]);
                orderedPairs.Add(pairOf[i]);
            }
            edges.Clear();
            edges.AddRange(ordered);
            pairOf.Clear();
            pairOf.AddRange(orderedPairs);
            return chain.IndexOf(0);
        }

        static bool InOnePlane(in Face a, in Face b) => math.dot(a.normal, b.normal) > kNearlyParallel && math.abs(a.distance - b.distance) <= kMargin;

        // Across the edge, into the surface: the side its outline is on, or where it lies on both (a wall standing on a
        // floor), the side the other surface faces, as the other side is under the other's brush
        static float3 Across(in Face face, in Face other, float3 start, float3 direction)
        {
            var across = math.normalize(math.cross(face.normal, direction));
            float below = 0, above = 0;
            foreach (var vertex in face.outline)
            {
                var side = math.dot(vertex - start, across);
                below = math.min(below, side);
                above = math.max(above, side);
            }
            var bothSides = below < -kEpsilon && above > kEpsilon;
            // in one plane with the other face (which overlaps it), away from the other face, where this one shows
            var coplanar = math.dot(face.normal, other.normal) > kNearlyParallel;
            if (bothSides ? (coplanar ? math.dot(other.centroid - start, across) > 0 : math.dot(other.normal, across) < 0) : -below > above)
                across = -across;
            return across;
        }

        static Half MakeHalf(in Face face, float3 across, ChiselDecalSurfaceTarget surface, float3 start, float3 direction, float length,
                             float uStart, float shown, float slantStart, float slantEnd, ChiselDecalJoins joins, Rect rect, ChiselDecalSettings settings,
                             ulong entityID, ulong renderMaterial, SurfaceDestinationFlags destinationFlags, bool lower)
        {
            var height = math.abs(settings.size.y);
            var origin = start + direction * (length * 0.5f);
            var decalToTree = new float4x4(new float4(direction, 0), new float4(across, 0), new float4(-face.normal, 0), new float4(origin, 1));

            // the image's v is 0.5 on the edge: down to 0 across A, up to 1 across B; u runs along the edge from uStart; the
            // image is the rect of the texture
            ChiselDecalSettings.TurnMapping(new float2(shown, lower ? -0.5f : 0.5f), new float2(uStart, 0.5f), settings.imageTurns, out var imageScale, out var imageOffset);
            var trimScale  = imageScale * (float2)rect.size;
            var trimOffset = (float2)rect.position + imageOffset * (float2)rect.size;
            var userScale  = math.all((float2)settings.uvScale == float2.zero) ? new float2(1) : (float2)settings.uvScale;
            var half = settings;
            half.center     = new float3(0, height * 0.25f, 0);
            // deep enough to reach a surface that bends a little away from this one across its width (a twisted rail's
            // top is two triangles), still flat next to its width
            half.size       = new float3(length, height * 0.5f, math.max(kMargin * 2, height * kHalfDepth));
            half.projection = ChiselDecalProjection.Orthographic;
            half.endSlant   = new float2(slantStart, slantEnd);
            // only the surfaces that face it, not ones standing across its range (a wall on the floor it lies on)
            half.maxAngle   = kHalfMaxAngle;
            half.uvScale    = userScale * trimScale;
            half.uvOffset   = (float2)settings.uvOffset + userScale * trimOffset;
            return new Half
            {
                decal = new ChiselDecalInstance
                {
                    entityID         = entityID,
                    decalToTree      = decalToTree,
                    settings         = half,
                    joins            = new ChiselDecalJoins
                    {
                        fold  = math.mul(joins.fold,  new float3x3(direction, across, -face.normal)),
                        start = math.mul(joins.start, new float3x3(direction, across, -face.normal)),
                        end   = math.mul(joins.end,   new float3x3(direction, across, -face.normal))
                    },
                    renderMaterial   = renderMaterial,
                    destinationFlags = destinationFlags
                },
                targets = null
            };
        }

        const float kHalfMaxAngle = 45;
        // how deep a half reaches in front of and behind its surface, per its height: a surface it draws on faces it within
        // kHalfMaxAngle (45 degrees), so across the half's width it bends away by no more than that width
        const float kHalfDepth = 1.0f;

        // The part of the line inside the face's outline, narrowing [from, to]
        static bool Clip(in Face face, float3 point, float3 direction, ref float from, ref float to)
        {
            var outline = face.outline;
            for (int i = 0; i < outline.Count; i++)
            {
                var v0 = outline[i];
                var v1 = outline[(i + 1) % outline.Count];
                var inward = math.cross(face.normal, v1 - v0);
                var scale  = math.length(inward);
                if (scale < kEpsilon)
                    continue;
                inward /= scale;
                if (math.dot(face.centroid - v0, inward) < 0)
                    inward = -inward;
                // dot(point + t direction - v0, inward) >= 0
                var slope  = math.dot(direction, inward);
                var offset = math.dot(point - v0, inward);
                if (math.abs(slope) < kEpsilon)
                {
                    // along an edge of the face: on it, up to kMargin outside (a neighbor nearly flush with it)
                    if (offset < -kMargin)
                        return false;
                    continue;
                }
                var t = -offset / slope;
                if (slope > 0) from = math.max(from, t);
                else           to   = math.min(to, t);
            }
            return from < to;
        }

        /// <summary>The surface (of its generator: the polygon's descriptionIndex) a decal target names for a brush's polygon</summary>
        public static int SurfaceOf(CSGTreeBrush brush, int polygonIndex)
        {
            var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            if (!blob.IsCreated || polygonIndex < 0 || polygonIndex >= blob.Value.polygons.Length)
                return -1;
            return blob.Value.polygons[polygonIndex].descriptionIndex;
        }

        /// <summary>
        /// The edge of a brush's polygon nearest to a point (both in the tree's space): its ends, and the polygon of the
        /// same brush on its other side
        /// </summary>
        public static bool NearestEdge(CSGTreeBrush brush, int polygonIndex, float3 treePoint, out float3 from, out float3 to, out int otherPolygon)
        {
            return NearestEdge(brush, polygonIndex, treePoint, out from, out to, out otherPolygon, out _);
        }

        /// <summary>The same, with the edge's number along the polygon's outline</summary>
        public static bool NearestEdge(CSGTreeBrush brush, int polygonIndex, float3 treePoint, out float3 from, out float3 to, out int otherPolygon, out int edgeIndex)
        {
            from = to = float3.zero;
            otherPolygon = -1;
            edgeIndex = -1;
            var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            if (!blob.IsCreated || polygonIndex < 0 || polygonIndex >= blob.Value.polygons.Length)
                return false;
            ref var mesh = ref blob.Value;
            ref var polygon = ref mesh.polygons[polygonIndex];
            var nodeToTree = brush.NodeToTreeSpaceMatrix;
            var nearest = float.PositiveInfinity;
            for (int e = 0; e < polygon.edgeCount; e++)
            {
                var edge = polygon.firstEdge + e;
                var next = polygon.firstEdge + (e + 1) % polygon.edgeCount;
                var a = math.transform(nodeToTree, mesh.localVertices[mesh.halfEdges[edge].vertexIndex]);
                var b = math.transform(nodeToTree, mesh.localVertices[mesh.halfEdges[next].vertexIndex]);
                var ab = b - a;
                var t = math.saturate(math.dot(treePoint - a, ab) / math.max(math.lengthsq(ab), 1e-12f));
                var distance = math.distancesq(treePoint, a + ab * t);
                if (distance >= nearest)
                    continue;
                nearest = distance;
                from = a;
                to = b;
                edgeIndex = e;
                // the polygon on the other side: the one across either half edge here that has both its vertices
                var vertexA = mesh.halfEdges[edge].vertexIndex;
                var vertexB = mesh.halfEdges[next].vertexIndex;
                otherPolygon = -1;
                for (int h = 0; h < 2 && otherPolygon < 0; h++)
                {
                    var twin = mesh.halfEdges[h == 0 ? edge : next].twinIndex;
                    if (twin < 0 || twin >= mesh.halfEdgePolygonIndices.Length)
                        continue;
                    var across = mesh.halfEdgePolygonIndices[twin];
                    if (across != polygonIndex && HasVertices(ref mesh, across, vertexA, vertexB))
                        otherPolygon = across;
                }
            }
            return nearest < float.PositiveInfinity;
        }

        /// <summary>
        /// The edge of what is drawn of a brush's polygon nearest a point, in the tree's space: where it meets another
        /// brush, too (the bottom of a riser on the step below), not only its own edges. False when nothing of it is drawn.
        /// </summary>
        public static bool NearestDrawnEdge(ChiselModelComponent model, CSGTreeBrush brush, int polygonIndex, float3 treePoint, out float3 from, out float3 to)
        {
            from = to = float3.zero;
            if (model == null || !model.Node.Valid || !brush.Valid)
                return false;
            var lookups = ChiselTreeLookup.Value;
            if (!lookups.HasTree(model.Node))
                return false;
            var data = lookups[model.Node];
            data.lastJobHandle.Complete();
            if (!data.brushRenderBufferLookup.IsCreated ||
                !data.brushRenderBufferLookup.TryGetValue(CompactHierarchyManager.GetCompactNodeID(brush), out var buffer) || !buffer.IsCreated)
                return false;
            ref var surfaces = ref buffer.Value.surfaces;
            if (polygonIndex < 0 || polygonIndex >= surfaces.Length)
                return false;
            ref var indices   = ref surfaces[polygonIndex].indices;
            ref var positions = ref surfaces[polygonIndex].colliderVertices;
            // an edge of the outline is one only one of its triangles has (either way round)
            var counts = new Dictionary<(int3, int3), int>();
            static int3 Key(float3 p) => (int3)math.round(p * 10000);
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                for (int c = 0; c < 3; c++)
                {
                    var ka = Key(positions[indices[i + c]]);
                    var kb = Key(positions[indices[i + (c + 1) % 3]]);
                    var key = Less(ka, kb) ? (ka, kb) : (kb, ka);
                    counts.TryGetValue(key, out var n);
                    counts[key] = n + 1;
                }
            }
            var nearest = float.PositiveInfinity;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                for (int c = 0; c < 3; c++)
                {
                    var a = positions[indices[i + c]];
                    var b = positions[indices[i + (c + 1) % 3]];
                    var ka = Key(a); var kb = Key(b);
                    if (counts[Less(ka, kb) ? (ka, kb) : (kb, ka)] != 1)
                        continue;
                    var ab = b - a;
                    var t = math.saturate(math.dot(treePoint - a, ab) / math.max(math.lengthsq(ab), 1e-12f));
                    var distance = math.distancesq(treePoint, a + ab * t);
                    if (distance >= nearest)
                        continue;
                    nearest = distance;
                    from = a;
                    to = b;
                }
            }
            return nearest < float.PositiveInfinity;

            static bool Less(int3 a, int3 b) => a.x != b.x ? a.x < b.x : (a.y != b.y ? a.y < b.y : a.z < b.z);
        }

        /// <summary>
        /// A drawn face of the node's brushes (other than the one given) that holds an edge and is drawn up to it: the
        /// surface across it when none can be seen past it (the underside of a tread's nose, above a riser)
        /// </summary>
        public static bool DrawnSurfaceOnEdge(ChiselModelComponent model, ChiselNodeComponent node, CSGTreeBrush exceptBrush, int exceptPolygon,
                                              float3 from, float3 to, out ChiselDecalSurfaceTarget target)
        {
            target = default;
            var brushes = new List<CSGTreeBrush>();
            if (node is ChiselGeneratorComponent generator)
                ChiselGeneratorParts.BrushesOf(generator, brushes);
            var middle = (from + to) * 0.5f;
            foreach (var brush in brushes)
            {
                var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
                if (!blob.IsCreated)
                    continue;
                var count = blob.Value.polygons.Length;
                for (int p = 0; p < count; p++)
                {
                    if ((brush == exceptBrush && p == exceptPolygon) || !PlaneHolds(brush, p, from, to) || !IsDrawn(model, brush, p))
                        continue;
                    if (!NearestDrawnEdge(model, brush, p, middle, out var edgeFrom, out var edgeTo) ||
                        !OnLine(edgeFrom, edgeTo, from, to))
                        continue;
                    target = ChiselGeneratorParts.TargetOfPolygon(node, brush, p);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether a segment lies on the line through two points (within kMargin)</summary>
        public static bool OnLine(float3 a, float3 b, float3 lineFrom, float3 lineTo)
        {
            var direction = math.normalizesafe(lineTo - lineFrom);
            if (math.lengthsq(direction) < 0.5f)
                return false;
            return math.length(math.cross(a - lineFrom, direction)) < kMargin && math.length(math.cross(b - lineFrom, direction)) < kMargin;
        }

        static bool HasVertices(ref BrushMeshBlob mesh, int polygonIndex, int vertexA, int vertexB)
        {
            ref var polygon = ref mesh.polygons[polygonIndex];
            bool foundA = false, foundB = false;
            for (int e = 0; e < polygon.edgeCount; e++)
            {
                var vertex = mesh.halfEdges[polygon.firstEdge + e].vertexIndex;
                foundA |= vertex == vertexA;
                foundB |= vertex == vertexB;
            }
            return foundA && foundB;
        }

        /// <summary>Whether a brush's polygon's plane holds the line through these points (in the tree's space)</summary>
        public static bool PlaneHolds(CSGTreeBrush brush, int polygonIndex, float3 a, float3 b)
        {
            var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            if (!blob.IsCreated || polygonIndex < 0 || polygonIndex >= blob.Value.localPlanes.Length)
                return false;
            var plane = math.mul(math.transpose(math.inverse(brush.NodeToTreeSpaceMatrix)), blob.Value.localPlanes[polygonIndex]);
            var length = math.length(plane.xyz);
            if (!(length > kEpsilon))
                return false;
            plane /= length;
            const float kOnPlane = kMargin;
            return math.abs(math.dot(plane.xyz, a) + plane.w) < kOnPlane && math.abs(math.dot(plane.xyz, b) + plane.w) < kOnPlane;
        }

        /// <summary>
        /// A surface of another brush in the model (of a generator that makes one brush) that lies along the edge from..to
        /// and goes on past it to beyond, facing against viewDirection: the surface that shows across an edge of the clicked
        /// brush. All in the model's space.
        /// </summary>
        public static bool SurfaceAcross(ChiselModelComponent model, ChiselNodeComponent clicked, float3 from, float3 to, float3 beyond,
                                         float3 viewDirection, out ChiselDecalSurfaceTarget target)
        {
            target = default;
            if (model == null)
                return false;
            var best = float.PositiveInfinity;
            foreach (var generator in model.GetComponentsInChildren<ChiselGeneratorComponent>())
            {
                if (generator == clicked || generator.hierarchyItem.Model != model || !generator.TopTreeNode.Valid ||
                    generator.TopTreeNode.Type != CSGNodeType.Brush)
                    continue;
                var brush = generator.OwnBrush;
                var blob  = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
                if (!blob.IsCreated)
                    continue;
                for (int p = 0; p < blob.Value.polygons.Length; p++)
                {
                    var polygonTarget = ChiselGeneratorParts.TargetOfPolygon(generator, brush, p);
                    if (!TryBrushFace(brush, polygonTarget, out var face) || math.dot(face.normal, viewDirection) >= 0 || !IsDrawn(model, brush, p))
                        continue;
                    if (math.abs(math.dot(face.normal, from) - face.distance) > kMargin || math.abs(math.dot(face.normal, to) - face.distance) > kMargin)
                        continue;
                    var onFace = beyond - face.normal * (math.dot(face.normal, beyond) - face.distance);
                    if (!Inside(face, onFace))
                        continue;
                    // of several, the one most in line with where the click went on to
                    var distance = math.distance(onFace, beyond);
                    if (distance >= best)
                        continue;
                    best = distance;
                    target = polygonTarget;
                }
            }
            return best < float.PositiveInfinity;
        }

        /// <summary>
        /// Whether the CSG drew any of a brush's polygon at its last build: false for a surface it discarded (inside
        /// another brush); true when the model hasn't been built. A surface a decal replaces is drawn as that decal.
        /// </summary>
        public static bool IsDrawn(ChiselModelComponent model, CSGTreeBrush brush, int polygonIndex)
        {
            if (model == null || !model.Node.Valid || !brush.Valid)
                return true;
            var lookups = ChiselTreeLookup.Value;
            if (!lookups.HasTree(model.Node))
                return true;
            var data = lookups[model.Node];
            data.lastJobHandle.Complete();
            if (!data.brushRenderBufferLookup.IsCreated ||
                !data.brushRenderBufferLookup.TryGetValue(CompactHierarchyManager.GetCompactNodeID(brush), out var buffer) || !buffer.IsCreated)
                return true;
            ref var surfaces = ref buffer.Value.surfaces;
            if (polygonIndex < 0 || polygonIndex >= surfaces.Length || surfaces[polygonIndex].indexCount > 0)
                return true;
            for (int s = 0; s < surfaces.Length; s++)
            {
                if (surfaces[s].decalEntityID != 0 && surfaces[s].baseSurfaceIndex == polygonIndex && surfaces[s].indexCount > 0)
                    return true;
            }
            return false;
        }

        static bool Inside(in Face face, float3 point)
        {
            var outline = face.outline;
            for (int i = 0; i < outline.Count; i++)
            {
                var v0 = outline[i];
                var inward = math.cross(face.normal, outline[(i + 1) % outline.Count] - v0);
                if (math.lengthsq(inward) < kEpsilon * kEpsilon)
                    continue;
                if (math.dot(face.centroid - v0, inward) < 0)
                    inward = -inward;
                if (math.dot(point - v0, math.normalize(inward)) < -kEpsilon)
                    return false;
            }
            return true;
        }

        /// <summary>An edge a trim decal can lie on: its two surfaces, and the edge's middle in the model's space</summary>
        public struct Edge
        {
            public ChiselDecalSurfaceTarget a, b;
            public float3 middle;
            // the edge: its number along a's outline, or b's with edgeOnB (ChiselDecalComponent.SetTrimEdge)
            public int    edgeIndex;
            public bool   edgeOnB;
        }

        /// <summary>The render material of a target's surface (its id), 0 when it has none or doesn't exist</summary>
        public static ulong MaterialOf(ChiselDecalSurfaceTarget target)
        {
            if (target.brush is not ChiselGeneratorComponent generator || target.surfaceIndex < 0 ||
                !TryBrushOf(generator, target, out var brush, out var polygon))
                return 0;
            return BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value.polygons[polygon].surface.parameters.parameter1;
        }

        /// <summary>
        /// Every edge in the model where a surface drawn with materialA meets one drawn with materialB, each once, the
        /// materialA surface first: edges of one brush, and where surfaces of two brushes meet (a wall standing on a floor).
        /// Only generators that make one brush.
        /// </summary>
        public static void EdgesBetween(ChiselModelComponent model, ulong materialA, ulong materialB, List<Edge> edges)
        {
            edges.Clear();
            if (model == null || materialA == 0 || materialB == 0)
                return;
            var seen = new HashSet<(ulong, int, int)>();
            foreach (var generator in model.GetComponentsInChildren<ChiselGeneratorComponent>())
            {
                if (generator.hierarchyItem.Model != model || !generator.TopTreeNode.Valid || generator.TopTreeNode.Type != CSGNodeType.Brush)
                    continue;
                var brush = generator.OwnBrush;
                var blob  = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
                if (!blob.IsCreated)
                    continue;
                ref var mesh = ref blob.Value;
                var nodeToTree = brush.NodeToTreeSpaceMatrix;
                var key = UnityEngine.EntityId.ToULong(generator.GetEntityId());
                for (int p = 0; p < mesh.polygons.Length; p++)
                {
                    if (mesh.polygons[p].surface.parameters.parameter1 != materialA)
                        continue;
                    ref var polygon = ref mesh.polygons[p];
                    for (int e = 0; e < polygon.edgeCount; e++)
                    {
                        var edge = polygon.firstEdge + e;
                        var next = polygon.firstEdge + (e + 1) % polygon.edgeCount;
                        var middle = (mesh.localVertices[mesh.halfEdges[edge].vertexIndex] + mesh.localVertices[mesh.halfEdges[next].vertexIndex]) * 0.5f;
                        if (!NearestEdge(brush, p, math.transform(nodeToTree, middle), out _, out _, out var other) || other < 0 ||
                            mesh.polygons[other].surface.parameters.parameter1 != materialB)
                            continue;
                        if (!seen.Add((key, math.min(p, other), math.max(p, other))))
                            continue;
                        edges.Add(new Edge
                        {
                            a         = new ChiselDecalSurfaceTarget { brush = generator, surfaceIndex = mesh.polygons[p].descriptionIndex, polygon = p + 1 },
                            b         = new ChiselDecalSurfaceTarget { brush = generator, surfaceIndex = mesh.polygons[other].descriptionIndex, polygon = other + 1 },
                            middle    = math.transform(nodeToTree, middle),
                            edgeIndex = e
                        });
                    }
                }
            }
            EdgesBetweenBrushes(model, materialA, materialB, edges);
        }

        // A surface of a generator's brush with one of the two materials, and its bounds
        struct MaterialFace
        {
            public ChiselGeneratorComponent generator;
            public int    surfaceIndex;
            public int    polygon;      // plus one, as a target has it
            public bool   isA, isB;
            public Face   face;
            public float3 min, max;
        }

        // Where a materialA surface of one brush meets a materialB surface of another, along an edge of either
        static void EdgesBetweenBrushes(ChiselModelComponent model, ulong materialA, ulong materialB, List<Edge> edges)
        {
            var faces = new List<MaterialFace>();
            foreach (var generator in model.GetComponentsInChildren<ChiselGeneratorComponent>())
            {
                if (generator.hierarchyItem.Model != model || !generator.TopTreeNode.Valid || generator.TopTreeNode.Type != CSGNodeType.Brush)
                    continue;
                var brush = generator.OwnBrush;
                var blob  = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
                if (!blob.IsCreated)
                    continue;
                for (int p = 0; p < blob.Value.polygons.Length; p++)
                {
                    var material = blob.Value.polygons[p].surface.parameters.parameter1;
                    if (material != materialA && material != materialB)
                        continue;
                    var surfaceIndex = blob.Value.polygons[p].descriptionIndex;
                    if (!TryBrushFace(brush, new ChiselDecalSurfaceTarget { surfaceIndex = surfaceIndex, polygon = p + 1 }, out var face))
                        continue;
                    float3 min = face.outline[0], max = face.outline[0];
                    foreach (var vertex in face.outline)
                    {
                        min = math.min(min, vertex);
                        max = math.max(max, vertex);
                    }
                    faces.Add(new MaterialFace { generator = generator, surfaceIndex = surfaceIndex, polygon = p + 1, isA = material == materialA, isB = material == materialB,
                                                 face = face, min = min - kMargin, max = max + kMargin });
                }
            }

            var seen = new HashSet<(ulong, int, ulong, int)>();
            foreach (var a in faces)
            {
                if (!a.isA)
                    continue;
                var keyA = UnityEngine.EntityId.ToULong(a.generator.GetEntityId());
                foreach (var b in faces)
                {
                    if (!b.isB || b.generator == a.generator || math.any(a.min > b.max) || math.any(b.min > a.max))
                        continue;
                    var keyB = UnityEngine.EntityId.ToULong(b.generator.GetEntityId());
                    // each pair of surfaces once, also when both materials are the same
                    var key = keyA < keyB ? (keyA, a.polygon, keyB, b.polygon) : (keyB, b.polygon, keyA, a.polygon);
                    if (!Meet(a.face, b.face, out var middle, out var edgeIndex, out var edgeOnB) || !seen.Add(key))
                        continue;
                    edges.Add(new Edge
                    {
                        a         = new ChiselDecalSurfaceTarget { brush = a.generator, surfaceIndex = a.surfaceIndex, polygon = a.polygon },
                        b         = new ChiselDecalSurfaceTarget { brush = b.generator, surfaceIndex = b.surfaceIndex, polygon = b.polygon },
                        middle    = middle,
                        edgeIndex = edgeIndex,
                        edgeOnB   = edgeOnB
                    });
                }
            }
        }

        // Two faces of different brushes that meet: their planes cross on a line along an edge of either, both reach a
        // stretch of it, and each has some of itself in front of the other's plane (not all of it inside the other's brush)
        static bool Meet(in Face a, in Face b, out float3 middle, out int edgeIndex, out bool edgeOnB)
        {
            middle = default;
            edgeIndex = -1;
            edgeOnB = false;
            if (!LineOf(a, b, (a.centroid + b.centroid) * 0.5f, default, out var point, out var direction, out var coplanar))
                return false;
            float from = float.NegativeInfinity, to = float.PositiveInfinity;
            if (!Clip(a, point, direction, ref from, ref to) || !Clip(b, point, direction, ref from, ref to) || to - from <= kMargin)
                return false;
            if (!HasEdgeOn(a, point, direction) && !HasEdgeOn(b, point, direction))
                return false;
            if (!coplanar && (!InFrontOf(a, b) || !InFrontOf(b, a)))
                return false;
            middle = point + direction * ((from + to) * 0.5f);
            edgeIndex = EdgeOn(a, point, direction);
            if (edgeIndex < 0)
            {
                edgeIndex = EdgeOn(b, point, direction);
                edgeOnB = true;
            }
            return edgeIndex >= 0;
        }

        // The number of the face's outline edge that lies on the line, -1 when none does
        static int EdgeOn(in Face face, float3 point, float3 direction)
        {
            var outline = face.outline;
            for (int i = 0; i < outline.Count; i++)
            {
                if (math.length(math.cross(outline[i] - point, direction)) < kMargin &&
                    math.length(math.cross(outline[(i + 1) % outline.Count] - point, direction)) < kMargin)
                    return i;
            }
            return -1;
        }

        // A line to keep to: the one the trim lay on
        struct GuideLine
        {
            public bool   enabled;
            public float3 point, direction;

            public readonly bool Holds(float3 from, float3 to)
            {
                return enabled && math.length(math.cross(from - point, direction)) < kMargin && math.length(math.cross(to - point, direction)) < kMargin;
            }
        }

        // The line two faces meet on, nearest to the reference point: an edge they share (up to kMargin apart), or for two
        // faces in one plane (brushes side by side, or overlapping) an edge of the one that runs through the other; failing
        // that, where their planes cross
        static bool LineOf(in Face a, in Face b, float3 reference, GuideLine guide, out float3 point, out float3 direction, out bool coplanar)
        {
            coplanar = math.dot(a.normal, b.normal) > kNearlyParallel;
            var inPlane = coplanar && math.abs(a.distance - b.distance) <= kMargin;
            point = default;
            direction = default;
            var best = float.PositiveInfinity;
            var onGuide = false;
            NearestSharedEdge(a, b, inPlane, reference, guide, ref onGuide, ref best, ref point, ref direction);
            NearestSharedEdge(b, a, inPlane, reference, guide, ref onGuide, ref best, ref point, ref direction);
            if (best < float.PositiveInfinity)
                return true;
            direction = math.cross(a.normal, b.normal);
            var lengthSq = math.lengthsq(direction);
            if (coplanar || lengthSq < kEpsilon * kEpsilon)
                return false;
            point = (math.cross(b.normal, direction) * a.distance + math.cross(direction, a.normal) * b.distance) / lengthSq;
            direction = math.normalize(direction);
            return true;
        }

        // Faces whose normals are closer than this (about 2.5 degrees) are nearly in one plane, where their planes cross is
        // no use
        const float kNearlyParallel = 0.999f;

        // The edge of the face, nearest to the reference point, that the other face shares, or that runs through the other
        // face when the two lie in one plane (not along its border)
        static void NearestSharedEdge(in Face face, in Face other, bool inPlane, float3 reference, GuideLine guide, ref bool onGuide, ref float best,
                                      ref float3 point, ref float3 direction)
        {
            var outline = face.outline;
            for (int i = 0; i < outline.Count; i++)
            {
                var from = outline[i];
                var along = outline[(i + 1) % outline.Count] - from;
                var length = math.length(along);
                if (length < kEpsilon)
                    continue;
                along /= length;
                var candidate = SharesEdge(other, from, along, length);
                if (!candidate && inPlane && !HasEdgeOn(other, from, along))
                {
                    float start = 0, end = length;
                    candidate = Clip(other, from, along, ref start, ref end) && end - start > kMargin;
                }
                if (!candidate)
                    continue;
                var t = math.clamp(math.dot(reference - from, along), 0, length);
                var distance = math.distance(reference, from + along * t);
                // the line the trim lay on wins as long as it is still there: dragging the decal off it doesn't move the
                // trim to another seam, only picking does
                var isGuide = guide.Holds(from, from + along * length);
                if (onGuide && !isGuide)
                    continue;
                if (distance >= best && !(isGuide && !onGuide))
                    continue;
                onGuide |= isGuide;
                best = distance;
                point = from;
                direction = along;
            }
        }

        // Whether an edge of the face lies on the line and overlaps its stretch [0, length] by more than kMargin
        static bool SharesEdge(in Face face, float3 point, float3 direction, float length)
        {
            var outline = face.outline;
            for (int i = 0; i < outline.Count; i++)
            {
                var v0 = outline[i];
                var v1 = outline[(i + 1) % outline.Count];
                if (math.length(math.cross(v0 - point, direction)) >= kMargin || math.length(math.cross(v1 - point, direction)) >= kMargin)
                    continue;
                var t0 = math.dot(v0 - point, direction);
                var t1 = math.dot(v1 - point, direction);
                if (math.min(length, math.max(t0, t1)) - math.max(0, math.min(t0, t1)) > kMargin)
                    return true;
            }
            return false;
        }

        static bool HasEdgeOn(in Face face, float3 point, float3 direction)
        {
            var outline = face.outline;
            for (int i = 0; i < outline.Count; i++)
            {
                if (math.length(math.cross(outline[i] - point, direction)) < kMargin &&
                    math.length(math.cross(outline[(i + 1) % outline.Count] - point, direction)) < kMargin)
                    return true;
            }
            return false;
        }

        // Some of the face lies in front of the other face's plane
        static bool InFrontOf(in Face face, in Face other)
        {
            foreach (var vertex in face.outline)
            {
                if (math.dot(other.normal, vertex) - other.distance > kMargin)
                    return true;
            }
            return false;
        }

        static bool Drawn(ChiselModelComponent model, ChiselDecalSurfaceTarget target)
        {
            if (target.brush is not ChiselGeneratorComponent generator || !TryBrushOf(generator, target, out var brush, out var polygon))
                return true;
            return IsDrawn(model, brush, polygon);
        }

        // A target's polygon of a brush: the one it was given, else the first with its surface (the surface is the
        // generator's, the polygon's descriptionIndex, as the decals' targets match it)
        static int PolygonOf(ref BrushMeshBlob mesh, ChiselDecalSurfaceTarget target)
        {
            var targeted = target.PolygonIn(ref mesh);
            if (targeted >= 0)
                return targeted;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                if (mesh.polygons[p].descriptionIndex == target.surfaceIndex)
                    return p;
            }
            return -1;
        }

        // a target's brush: the one its part names, else the first of the generator with the surface
        static bool TryBrushOf(ChiselGeneratorComponent generator, ChiselDecalSurfaceTarget target, out CSGTreeBrush brush, out int polygon)
        {
            if (target.part.valid)
            {
                polygon = -1;
                if (!ChiselGeneratorParts.TryResolve(generator, target.part, out brush))
                    return false;
                return TryBrushOf(brush, target, out brush, out polygon);
            }
            return TryBrushOf(generator.TopTreeNode, target, out brush, out polygon);
        }

        static bool TryBrushOf(CSGTreeNode node, ChiselDecalSurfaceTarget target, out CSGTreeBrush brush, out int polygon)
        {
            brush = default;
            polygon = -1;
            if (!node.Valid)
                return false;
            if (node.Type == CSGNodeType.Brush)
            {
                brush = (CSGTreeBrush)node;
                var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
                if (!blob.IsCreated)
                    return false;
                polygon = PolygonOf(ref blob.Value, target);
                return polygon >= 0;
            }
            for (int i = 0; i < node.Count; i++)
            {
                if (TryBrushOf(node[i], target, out brush, out polygon))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// For a target on every brush of a part: how what is on its own brush's surface moves onto the same surface of each
        /// other brush of the part, in the model's space (one per brush that has the surface, its own left out)
        /// </summary>
        public static void CopiesOnEveryPart(ChiselDecalSurfaceTarget target, List<float4x4> copies)
        {
            var lookup = new ChiselGeneratorParts.Lookup();
            copies.Clear();
            if (!target.part.valid || !target.part.all || target.brush is not ChiselGeneratorComponent generator ||
                !TryFace(target, out _, out var own, lookup) || !TryFrame(own, out var ownFrame))
                return;
            var toOwn = math.fastinverse(ownFrame);
            var count = ChiselGeneratorParts.CountOf(generator, target.part.role, lookup);
            var ownPlace = ChiselGeneratorParts.PlaceOf(target.part, count);
            for (int place = 0; place < count; place++)
            {
                if (place == ownPlace)
                    continue;
                var other = target;
                other.part = ChiselGeneratorParts.AtPlace(target.part, place);
                if (TryFace(other, out _, out var face, lookup) && TryFrame(face, out var frame))
                    copies.Add(math.mul(frame, toOwn));
            }
        }

        /// <summary>The middle of a target's surface and its normal, in its model's space</summary>
        public static bool TryCenter(ChiselDecalSurfaceTarget target, out float3 center, out float3 normal)
        {
            center = normal = float3.zero;
            if (!TryFace(target, out _, out var face))
                return false;
            center = face.centroid;
            normal = face.normal;
            return true;
        }

        // A surface's place and turn: its centroid, its normal as z, its first edge as x
        static bool TryFrame(in Face face, out float4x4 frame)
        {
            frame = float4x4.identity;
            if (face.outline == null || face.outline.Count < 2)
                return false;
            var x = face.outline[1] - face.outline[0];
            x -= face.normal * math.dot(x, face.normal);
            if (math.lengthsq(x) < kEpsilon * kEpsilon)
                return false;
            x = math.normalize(x);
            var y = math.cross(face.normal, x);
            frame = new float4x4(new float4(x, 0), new float4(y, 0), new float4(face.normal, 0), new float4(face.centroid, 1));
            return true;
        }

        // A target's surface, of the first brush of its component that has it (depth first)
        static bool TryFace(ChiselDecalSurfaceTarget target, out ChiselModelComponent model, out Face face, ChiselGeneratorParts.Lookup lookup = null)
        {
            face = default;
            model = null;
            if (target.brush == null || target.surfaceIndex < 0 || target.brush is not ChiselGeneratorComponent generator)
                return false;
            model = generator.hierarchyItem.Model;
            if (model == null)
                return false;
            // the brush its part names (a step of stairs); a part that is gone draws nothing
            if (target.part.valid)
                return ChiselGeneratorParts.TryResolve(generator, target.part, out var brush, lookup) && TryBrushFace(brush, target, out face);
            return TryFace(generator.TopTreeNode, target, out face);
        }

        static bool TryFace(CSGTreeNode node, ChiselDecalSurfaceTarget target, out Face face)
        {
            face = default;
            if (!node.Valid)
                return false;
            if (node.Type == CSGNodeType.Brush)
                return TryBrushFace((CSGTreeBrush)node, target, out face);
            for (int i = 0; i < node.Count; i++)
            {
                if (TryFace(node[i], target, out face))
                    return true;
            }
            return false;
        }

        static bool TryBrushFace(CSGTreeBrush brush, ChiselDecalSurfaceTarget target, out Face face)
        {
            face = default;
            var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            if (!blob.IsCreated)
                return false;
            ref var mesh = ref blob.Value;
            var polygonIndex = PolygonOf(ref mesh, target);
            if (polygonIndex < 0 || polygonIndex >= mesh.localPlanes.Length)
                return false;
            var nodeToTree = brush.NodeToTreeSpaceMatrix;
            var planeToTree = math.transpose(math.inverse(nodeToTree));
            var plane = math.mul(planeToTree, mesh.localPlanes[polygonIndex]);
            var normalLength = math.length(plane.xyz);
            if (!(normalLength > kEpsilon))
                return false;
            ref var polygon = ref mesh.polygons[polygonIndex];
            var outline = new List<float3>(polygon.edgeCount);
            var centroid = float3.zero;
            for (int e = 0; e < polygon.edgeCount; e++)
            {
                var vertex = math.transform(nodeToTree, mesh.localVertices[mesh.halfEdges[polygon.firstEdge + e].vertexIndex]);
                outline.Add(vertex);
                centroid += vertex;
            }
            if (outline.Count < 3)
                return false;
            face = new Face
            {
                normal   = plane.xyz / normalLength,
                distance = -plane.w / normalLength,
                centroid = centroid / outline.Count,
                outline  = outline
            };
            return true;
        }
    }
}
