using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    // how a torus's tube, after where it starts and ends, is split into surfaces
    public enum TorusMaterialLayout : byte
    {
        [InspectorName("One Material"), Tooltip("One surface for all of the tube")]
        [EnumToggleIcon("torus_one_material", "One Material: one surface for all of the tube")]
        OneMaterial,
        [InspectorName("Per Piece"), Tooltip("A surface for each piece round the ring")]
        [EnumToggleIcon("torus_per_piece", "Per Piece: a surface for each piece round the ring")]
        PerPiece,
        [InspectorName("Per Tube Side"), Tooltip("A surface for each side round the tube, all the way round the ring")]
        [EnumToggleIcon("torus_per_tube_side", "Per Tube Side: a surface for each side round the tube, all the way round the ring")]
        PerTubeSide,
        [InspectorName("Per Face"), Tooltip("A surface for each face: each side round the tube of each piece round the ring")]
        [EnumToggleIcon("torus_per_face", "Per Face: a surface for each side round the tube of each piece round the ring")]
        PerFace
    }

    [Serializable]
    public struct ChiselTorus : IBranchGenerator, IChiselSurfaceNames
    {
        readonly static ChiselTorus kDefaultSettings = new()
        {
            tubeWidth           = 0.5f,
            tubeHeight          = 0.5f,
            outerDiameter       = 1.0f,
            offsetY             = 0,
            tubeRotation        = 0,
            start               = 0.0f,
            end                 = 0.0f,
            horizontalSegments  = 8,
            verticalSegments    = 8,
            materialLayout      = TorusMaterialLayout.PerPiece,
            fitCircle           = true
        };
		public static ref readonly ChiselTorus DefaultSettings => ref kDefaultSettings;

        // elliptical: its outside and its tube each have a width along x and one along z (TorusRing); not elliptical, those
        // along z are those along x
        [Tooltip("Whether it can be wider one way than the other; otherwise its diameter is the same all round")]
        [MarshalAs(UnmanagedType.U1)]
        [BoolToggleIcons("Outline", "outline_circle", "Round: as wide in every direction", "outline_ellipse", "Elliptical: a width and a depth of its own")]
		public bool     isElliptical;

        [Tooltip("Whether the tube's sides are fitted to its width and height; otherwise only its corners are on the oval that wide and high, and it can be smaller")]
        [MarshalAs(UnmanagedType.U1)]
        public bool     fitCircle;

        [Tooltip("How many sides the tube has")]
        public int      verticalSegments;
        [Tooltip("How many pieces a full ring is made of, each a brush; a part of one has pieces as long, as many as fit")]
        public int      horizontalSegments;

        // the height of its middle, so its top or bottom can be moved without the other
        [Tooltip("How far above the object's position the middle of the tube is; dragging the top or bottom handle changes it")]
        [DistanceValue] public float    offsetY;

        // its width and, when elliptical, its depth on the same row
        [ConditionalName("Outer Diameter"), ConditionalPair(nameof(outerDiameterZ), nameof(isElliptical)),
            Tooltip("How wide the whole torus is across its outside; when elliptical, X is its width and Z its depth")]
		[DistanceValue] public float    outerDiameter;
        [HideInInspector]
		[DistanceValue] public float    outerDiameterZ;
        // added to its width and depth: it is split at every 90 degrees a straight side is at, with the side in between
        [ConditionalName("Straight Length"), ConditionalPair(nameof(straightLengthZ)),
            Tooltip("How long its straight sides are between its round ends, 0 for none: X along x at its front and back, Z along z at its left and right")]
        [DistanceValue] public float    straightLengthX;
        [HideInInspector]
        [DistanceValue] public float    straightLengthZ;
        // its width and, when elliptical, its width at the front and back on the same row
        [ConditionalName("Tube Width"), ConditionalPair(nameof(tubeWidthZ), nameof(isElliptical)),
            Tooltip("How wide the tube is, from the hole to the outside; when elliptical, X at its left and right and Z at its front and back")]
        [DistanceValue] public float    tubeWidth;
        // 0 when saved before there was one
        [HideInInspector]
        [DistanceValue] public float    tubeWidthZ;
        [Tooltip("How high the tube is")]
        [DistanceValue] public float    tubeHeight;
        [Tooltip("How far the tube's sides are turned around it, in degrees")]
        [AngleValue] public float    tubeRotation;
        // Where it starts and where it ends, as positions on its outline (RingOutline): one on a straight side stays at its
        // part of that side, one on a round part at its angle, whatever the lengths of its sides. Shown as a part of the
        // way round. Ending where it starts, it goes all the way round; ending before, it goes on round past 0
        [Tooltip("Where the torus starts, as a part of the way round it, from its left: each straight side and each quarter of its round part an equal part"), RingPart(nameof(straightLengthX), nameof(straightLengthZ))]
        public float    start;
        [Tooltip("Where the torus ends, as a part of the way round it; where it starts for a closed ring, just before it on a straight side for a ring with a gap"), RingPart(nameof(straightLengthX), nameof(straightLengthZ))]
        public float    end;
        [Tooltip("How its tube is split into surfaces, after where it starts and ends: one for all of it, one for each piece round the ring, one for each side round the tube, or one for each face")]
        [EnumToggleButtons] public TorusMaterialLayout materialLayout;


        #region Properties

        internal const float kMinTubeDiameter = 0.1f;
        // in positions on its outline (RingOutline): the least it is built going round, a degree of a round part
        internal const float kMinLength       = 1 / 90.0f;

        // the inner diameter along x
        public float InnerDiameter { get { return math.max(0, outerDiameter - (tubeWidth * 2)); } set { tubeWidth = math.max(kMinTubeDiameter, (outerDiameter - value) * 0.5f); } }

        // how deep it is for its width
        public readonly float DepthScale => (isElliptical && outerDiameter > 0) ? outerDiameterZ / outerDiameter : 1.0f;

        // along x and along z; without a tube width along z, the tube is stretched as the outside is
        internal readonly float2 OuterDiameters => new(outerDiameter, isElliptical ? outerDiameterZ : outerDiameter);
        internal readonly float2 TubeWidths     => new(tubeWidth, (isElliptical && tubeWidthZ > 0) ? tubeWidthZ : tubeWidth * DepthScale);
        #endregion

        #region Generate
        public int PrepareAndCountRequiredBrushMeshes()
        {
            return BrushMeshFactory.TorusRing.CountPieces(in this);
        }

        // built all at once, by GenerateNodes
        public readonly int PrepareBatches() => 0;
        public readonly bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;

        public readonly bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent)// Indirect
        {
            NativeList<BlobAssetReference<BrushMeshBlob>> generatedBrushMeshes;
			using var _generatedBrushMeshes = generatedBrushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(nodes.Length, Allocator.Temp);
            
            generatedBrushMeshes.Resize(nodes.Length, NativeArrayOptions.ClearMemory);
            if (!BrushMeshFactory.GenerateTorus(generatedBrushMeshes,
                                                in this,
                                                in surfaceDefinitionBlob,
                                                allocator))// Indirect
			{
                for (int i = 0; i < generatedBrushMeshes.Length; i++)
                {
                    if (generatedBrushMeshes[i].IsCreated)
                        generatedBrushMeshes[i].Dispose();
                    generatedBrushMeshes[i] = default;
                }
                return false;
            }

            for (int i = 0; i < generatedBrushMeshes.Length; i++)
                nodes[i] = GeneratedNode.GenerateBrush(generatedBrushMeshes[i]); // Confirmed to dispose
			return true;
        }

        public void Dispose() { }
        #endregion

        #region Surfaces
        internal const int kCapSurfaces = 2;

        // how many surfaces its tube has, after where it starts and ends
        internal readonly int SideSurfaceCount => SideSurfaceCountOf(BrushMeshFactory.TorusRing.CountPieces(in this));

        internal readonly int SideSurfaceCountOf(int pieces)
        {
            switch (materialLayout)
            {
                case TorusMaterialLayout.PerPiece:    return pieces;
                case TorusMaterialLayout.PerTubeSide: return verticalSegments;
                case TorusMaterialLayout.PerFace:     return pieces * verticalSegments;
                default:                              return 1;
            }
        }

        // the surface of a face of the tube: of a piece round the ring, a side round the tube
        internal readonly int SideSurface(int piece, int tubeSide)
        {
            switch (materialLayout)
            {
                case TorusMaterialLayout.PerPiece:    return kCapSurfaces + piece;
                case TorusMaterialLayout.PerTubeSide: return kCapSurfaces + tubeSide;
                case TorusMaterialLayout.PerFace:     return kCapSurfaces + piece * verticalSegments + tubeSide;
                default:                              return kCapSurfaces;
            }
        }

        [BurstDiscard]
        public int RequiredSurfaceCount { get { return kCapSurfaces + SideSurfaceCount; } }

        // where it starts and ends going round, then its tube's, counted from 1: all of it, its pieces round the ring, its
        // sides round the tube, or each side of each piece
        [BurstDiscard]
        public readonly string GetSurfaceName(int index)
        {
            if (index == 0) return "Start";
            if (index == 1) return "End";
            var side = index - kCapSurfaces;
            if (side < 0 || side >= SideSurfaceCount)
                return null;
            switch (materialLayout)
            {
                case TorusMaterialLayout.PerPiece:    return "Piece " + (side + 1);
                case TorusMaterialLayout.PerTubeSide: return ChiselSurfaceNames.Side(side + 1);
                case TorusMaterialLayout.PerFace:     return $"Piece {side / verticalSegments + 1}, Side {side % verticalSegments + 1}";
                default:                              return "Tube";
            }
        }

        // closed, it has no start or end
        [BurstDiscard]
        public readonly bool IsSurfaceUsed(int index) { return index >= 2 || !BrushMeshFactory.TorusRing.IsClosed(in this); }

        // new, its tube starts smoothed
        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition)
        {
            var surfaces = surfaceDefinition.surfaces;
            for (int i = kCapSurfaces; i < surfaces.Length; i++)
            {
                if (!surfaces[i].HasMaterial)
                    surfaces[i].surfaceDetails.smoothingGroup = kSmoothingGroup;
            }
        }

        internal const uint kSmoothingGroup = 1;

        // without a hole (its tube reaching its middle, one way or both) its pieces meet there, not only the ones next to
        // each other
        internal readonly bool PiecesMeetInTheMiddle => math.cmin(OuterDiameters - TubeWidths * 2) <= CSGConstants.kFatPlaneWidthEpsilon;

        // its tube's surfaces, by its material layout: along A the pieces round the ring, along B the sides round the tube
        [BurstDiscard]
        public readonly SurfaceGrid TubeSurfaces
        {
            get
            {
                var pieces   = BrushMeshFactory.TorusRing.CountPieces(in this);
                var perPiece = materialLayout == TorusMaterialLayout.PerPiece    || materialLayout == TorusMaterialLayout.PerFace;
                var perSide  = materialLayout == TorusMaterialLayout.PerTubeSide || materialLayout == TorusMaterialLayout.PerFace;
                return new SurfaceGrid
                {
                    first   = kCapSurfaces,
                    countA  = perPiece ? pieces : 1,
                    countB  = perSide ? verticalSegments : 1,
                    closedA = BrushMeshFactory.TorusRing.IsClosed(in this),
                    closedB = true,
                    meetA   = PiecesMeetInTheMiddle,
                    bit     = kSmoothingGroup
                };
            }
        }

        // whether a direction has a helper: round the ring with a surface for each piece, round the tube with one for each
        // side; with one surface for all of it, one for both
        [BurstDiscard] public readonly bool HasRoundTheRingSmoothing => materialLayout == TorusMaterialLayout.PerPiece    || materialLayout == TorusMaterialLayout.PerFace;
        [BurstDiscard] public readonly bool HasRoundTheTubeSmoothing => materialLayout == TorusMaterialLayout.PerTubeSide || materialLayout == TorusMaterialLayout.PerFace;

        // where the faces of the tube meet round the ring
        [BurstDiscard]
        public readonly Smoothing RoundTheRing(ChiselSurface[] surfaces) { return SurfaceSmoothing.AlongA(surfaces, TubeSurfaces); }

        // where the faces of the tube meet round the tube
        [BurstDiscard]
        public readonly Smoothing RoundTheTube(ChiselSurface[] surfaces) { return SurfaceSmoothing.AlongB(surfaces, TubeSurfaces); }

        // all of the tube, both ways
        [BurstDiscard]
        public readonly Smoothing Tube(ChiselSurface[] surfaces) { return SurfaceSmoothing.Combine(RoundTheRing(surfaces), RoundTheTube(surfaces)); }

        // one way set, the other kept (when it is mixed, it becomes unsmoothed)
        [BurstDiscard]
        public readonly void SetRoundTheRing(ChiselSurface[] surfaces, Smoothing value)
        {
            SurfaceSmoothing.Write(surfaces, TubeSurfaces, SurfaceSmoothing.IsSmoothed(value), RoundTheTube(surfaces) == Smoothing.Smoothed);
        }

        [BurstDiscard]
        public readonly void SetRoundTheTube(ChiselSurface[] surfaces, Smoothing value)
        {
            SurfaceSmoothing.Write(surfaces, TubeSurfaces, RoundTheRing(surfaces) == Smoothing.Smoothed, SurfaceSmoothing.IsSmoothed(value));
        }

        [BurstDiscard]
        public readonly void SetTube(ChiselSurface[] surfaces, Smoothing value)
        {
            var smoothed = SurfaceSmoothing.IsSmoothed(value);
            SurfaceSmoothing.Write(surfaces, TubeSurfaces, smoothed, smoothed);
        }
        #endregion

        #region Validation
        public bool Validate()
        {
            tubeWidth			= math.max(tubeWidth,  kMinTubeDiameter);
            tubeHeight			= math.max(tubeHeight, kMinTubeDiameter);
            outerDiameter		= math.max(outerDiameter, tubeWidth * 2);
            tubeWidthZ          = isElliptical ? math.max(TubeWidths.y, kMinTubeDiameter) : tubeWidth;
            outerDiameterZ      = isElliptical ? math.max(outerDiameterZ, tubeWidthZ * 2) : outerDiameter;

            horizontalSegments	= math.max(horizontalSegments, 3);
            verticalSegments	= math.max(verticalSegments, 3);

            straightLengthX     = math.max(straightLengthX, 0);
            straightLengthZ     = math.max(straightLengthZ, 0);

            // where it starts and ends, from 0 to a turn round
            start               = math.select(start, 0, !math.isfinite(start));
            end                 = math.select(end,   0, !math.isfinite(end));
            start              -= RingOutline.kTurn * math.floor(start / RingOutline.kTurn);
            end                -= RingOutline.kTurn * math.floor(end   / RingOutline.kTurn);
            return true;
        }

        [BurstDiscard]
        public void GetWarningMessages(IChiselMessageHandler messages) { }
        #endregion

        #region Reset
        public void Reset() { this = DefaultSettings; }
        #endregion
    }

    [Serializable]
    public class ChiselTorusDefinition : SerializedBranchGenerator<ChiselTorus>
    {
        public const string kNodeTypeName = "Torus";

        //[NamedItems(overflow = "Surface {0}")]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        #region OnEdit
        //
        //


        // the tube where each piece starts and ends, and the lines between them; closed, the last is the first
        internal static void DrawOutline(IChiselHandleRenderer renderer, ChiselTorusDefinition definition, float3[] vertices)
        {
            var vertSegments	= definition.settings.verticalSegments;
            var ends            = vertices.Length / vertSegments;
            var isClosed        = BrushMeshFactory.TorusRing.IsClosed(in definition.settings);
            var horzSegments	= isClosed ? ends - 1 : ends;
            var level           = 1e-5f * math.max(1, definition.settings.tubeHeight);
            
            var prevColor		= renderer.color;
            renderer.color = ChiselHandleColors.Segment(prevColor);
            for (int i = 0, j = 0; i < horzSegments; i++, j += vertSegments)
            {
                // an open ring's ends are sides, their outlines edges; elsewhere a level piece of the tube is flat on both
                // sides of the line
                var isEnd = !isClosed && (i == 0 || i == horzSegments - 1);
                for (int k0 = vertSegments - 1, k1 = 0; k1 < vertSegments; k0 = k1, k1++)
                {
                    var from = vertices[j + k0];
                    var to   = vertices[j + k1];
                    if (!isEnd && math.abs(from.y - to.y) <= level)
                        renderer.RenderFlatLine(from, to, from.y > definition.settings.offsetY ? math.up() : math.down());
                    else
                        renderer.RenderLine(from, to);
                }
            }

            for (int k = 0; k < vertSegments; k++)
            {
                for (int i = 0, j = 0; i < ends - 1; i++, j += vertSegments)
                    renderer.RenderLine(vertices[j + k], vertices[j + k + vertSegments]);
            }
            renderer.color = prevColor;
        }

        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            float3[] vertices = null;
            if (BrushMeshFactory.GenerateTorusVertices(this, ref vertices))
                DrawOutline(renderer, this, vertices);
        }

        public override void OnEdit(IChiselHandles handles)
        {
            var normal			= Vector3.up;

            var baseColor = handles.color;
            handles.color = handles.GetStateColor(baseColor, false, false);
            DrawOutline(handles);
            handles.color = baseColor;

            var center      = normal * settings.offsetY;
            var topPoint    = normal * (settings.offsetY + settings.tubeHeight * 0.5f);
            var bottomPoint = normal * (settings.offsetY - settings.tubeHeight * 0.5f);

            if (handles.generatorState is not HandleState size)
                handles.generatorState = size = new HandleState(handles, normal);

            // while an angle or a curved piece is hovered or dragged, only it is measured
            var focus = AngleHandles(handles, normal, center, size);
            SideHandles(handles, size, center);
            focus |= settings.isElliptical ? EllipseHandles(handles, size, center) : CircleHandles(handles, size, center);
            StraightEdges(handles, center);

            // between the top and bottom points, as the stairs have it
            handles.DrawLine(topPoint, bottomPoint, lineMode: LineMode.NoZTest, thickness: 1.0f, dashSize: 2.0f);

            // the side opposite the dragged one stays where it is
            var bottomDragged = handles.DoDirectionHandle(ref bottomPoint, -normal);
            var topDragged    = handles.DoDirectionHandle(ref topPoint, normal);
            if (bottomDragged || topDragged)
                (settings.tubeHeight, settings.offsetY) = ChiselGeneratorLimits.SizeAndMiddle(bottomPoint.y, topPoint.y, ChiselTorus.kMinTubeDiameter, highDragged: topDragged);

            // one being typed in stays
            if (focus && !handles.isEditingMeasurement)
                return;

            var bottom = settings.offsetY - settings.tubeHeight * 0.5f;
            var height = settings.tubeHeight;
            if (math.any(Straight != 0))
            {
                // with straight sides, its height
                handles.DoHeightMeasurement(ref height, normal * bottom, normal * (bottom + height), (settings.OuterDiameters.x + Straight.x) * 0.5f);
            } else if (!settings.isElliptical)
            {
                // round: one diameter, and its height, as the cylinder has them
                var diameter = settings.outerDiameter;
                handles.DoDiameterMeasurement(ref diameter, normal * (bottom + height), normal * bottom, name: "Outer Diameter");
                size.ResizeX(ref settings, diameter);
                handles.DoHeightMeasurement(ref height, normal * bottom, normal * (bottom + height), settings.outerDiameter * 0.5f);
            } else
            {
                // the sizes of the box around it
                var box = new Bounds(normal * settings.offsetY, new Vector3(settings.outerDiameter, height, settings.outerDiameterZ));
                if (handles.DoBoxMeasurements(ref box))
                {
                    size.ResizeX(ref settings, box.size.x);
                    size.ResizeZ(ref settings, box.size.z);
                    height = box.size.y;
                }
            }
            // a typed height keeps its bottom where it is
            if (height != settings.tubeHeight)
                (settings.tubeHeight, settings.offsetY) = ChiselGeneratorLimits.SizeAndMiddle(bottom, bottom + height, ChiselTorus.kMinTubeDiameter, highDragged: true);
        }

        float2 Straight => new(settings.straightLengthX, settings.straightLengthZ);

        // the middle of the quarter a side of it is in, seen from above: its curved piece's, moved out by its straight sides
        float2 QuarterMiddle(float2 side) => math.sign(side) * Straight * 0.5f;

        // The points in the middle of its sides, facing out, where its outside is furthest from its middle: one dragged, the
        // one across from it as far out, as its middle stays. Dragged past the middle it grows again. Each step of a drag
        // resizes it as it was when the drag started
        void SideHandles(IChiselHandles handles, HandleState state, Vector3 center)
        {
            if (!state.sizing)
                state.sizeFrom = settings;
            var half     = (settings.OuterDiameters + Straight) * 0.5f;
            var snapping = handles.moveSnappingSteps;
            var held     = false;
            for (int i = 0; i < 4; i++)
            {
                var axis      = i < 2 ? 0 : 1;
                var direction = axis == 0 ? Vector3.right : Vector3.forward;
                if ((i & 1) == 1)
                    direction = -direction;
                var point = center + direction * half[axis];
                if (handles.DoDirectionHandle(ref point, direction, axis == 0 ? snapping.x : snapping.z))
                    ResizeAll(state.sizeFrom, axis, math.abs(Vector3.Dot(point - center, direction)) * 2);
                held |= handles.lastHandleIsDragged;
            }
            state.sizing = held;
        }

        // Its whole width (0) or depth (1), from how it was: what is more than its round part is its straight sides. With
        // none left, its round part is that long, its tube as wide as fits; round, it is as deep or as wide the other way
        // as it was, by its straight sides that way
        void ResizeAll(in ChiselTorus from, int axis, float length)
        {
            var round    = from.OuterDiameters;
            var straight = new float2(from.straightLengthX, from.straightLengthZ);
            var tube     = from.TubeWidths;
            straight[axis] = math.max(0, length - round[axis]);
            if (length < round[axis])
            {
                length = math.max(length, ChiselTorus.kMinTubeDiameter * 2);
                if (settings.isElliptical)
                    round[axis] = length;
                else
                {
                    var other = 1 - axis;
                    straight[other] += round[other] - length;
                    round = length;
                }
                tube = math.clamp(tube, ChiselTorus.kMinTubeDiameter, round * 0.5f);
            }
            settings.outerDiameter   = round.x;
            settings.outerDiameterZ  = round.y;
            settings.tubeWidth       = tube.x;
            settings.tubeWidthZ      = tube.y;
            settings.straightLengthX = straight.x;
            settings.straightLengthZ = straight.y;
        }

        // Where it starts and where it ends, knobs on rings around its middle the shape of its outline, the end's further
        // out, with a line to each from the hole. Where it ends stays when its start is dragged, and the other way round;
        // dragged past the other, it goes round the other way from there. Each catches on the other, and on where the other
        // is across from. Going all the way round, dragged on from there it opens on the side it is dragged to, the knob
        // dragged then being its other end. Returns whether one has focus
        bool AngleHandles(IChiselHandles handles, Vector3 normal, Vector3 center, HandleState state)
        {
            var outline    = BrushMeshFactory.TorusRing.Outline(in settings);
            BrushMeshFactory.TorusRing.Ends(in settings, out var from, out var to, out _);
            using var ring = new BrushMeshFactory.TorusRing(in settings, Unity.Collections.Allocator.Temp);
            var innerStart = new Vector3(ring.inner[0].x, center.y, ring.inner[0].y);
            var innerEnd   = new Vector3(ring.inner[ring.Pieces].x, center.y, ring.inner[ring.Pieces].y);

            // the first knob shows its end while it is dragged as that
            var swapped     = state.knobsSwapped;
            var first       = swapped ? to : from;
            var firstMoved  = swapped
                ? handles.DoAngleRingHandle(ref first, center, normal, Vector3.left, outline, "Change End", name: "End", lineFrom: innerEnd, ring: 1)
                : handles.DoAngleRingHandle(ref first, center, normal, Vector3.left, outline, "Change Start", name: "Start", lineFrom: innerStart);
            var firstHeld   = handles.lastHandleIsDragged;
            var focus       = handles.lastHandleHadFocus | firstHeld;
            var second      = swapped ? from : to;
            var secondMoved = swapped
                ? handles.DoAngleRingHandle(ref second, center, normal, Vector3.left, outline, "Change Start", name: "Start", lineFrom: innerStart)
                : handles.DoAngleRingHandle(ref second, center, normal, Vector3.left, outline, "Change End", name: "End", lineFrom: innerEnd, ring: 1);
            var secondHeld  = handles.lastHandleIsDragged;
            focus |= handles.lastHandleHadFocus | secondHeld;

            if (firstMoved)  MoveKnob(!swapped, first,  state);
            if (secondMoved) MoveKnob(swapped,  second, state);
            if (!firstHeld && !secondHeld)
                state.EndTurn();
            return focus;
        }

        // in positions on its outline: how near the other end, or where it is across from, a knob catches on it; 3 degrees
        // of a round part
        const float kKnobCatch = 1 / 30.0f;

        // A knob moved to a position on its outline: where it starts or where it ends, past the other end and round as far
        // as it goes. Near the other end it is at it, all the way round, and near where that is across from (see
        // RingOutline.Across), at that. Dragged on from all the way round, as it was when the drag started, it opens on that side, and
        // the knob is its other end from then on
        void MoveKnob(bool isStart, float position, HandleState state)
        {
            BrushMeshFactory.TorusRing.Ends(in settings, out var from, out var to, out var closed);
            if (!state.turning)
            {
                state.turning      = true;
                state.turnedClosed = closed;
            }
            var other   = isStart ? to : from;
            var outline = BrushMeshFactory.TorusRing.Outline(in settings);
            if (math.abs(RingOutline.Turned(other, position)) < kKnobCatch)
                position = other;
            else if (math.abs(RingOutline.Turned(outline.Across(other), position)) < kKnobCatch)
                position = outline.Across(other);
            else if (closed && state.turnedClosed && (isStart ? RingOutline.Turned(from, position) < 0 : RingOutline.Turned(to, position) > 0))
            {
                state.knobsSwapped = !state.knobsSwapped;
                isStart = !isStart;
            }
            position -= RingOutline.kTurn * math.floor(position / RingOutline.kTurn);
            if (isStart)
                settings.start = position;
            else
                settings.end   = position;
        }

        // What its handles keep between edits. The curved pieces of its outside and of its hole, each a quarter around the
        // middle of its quarter, from +z towards +x (in the handles' degrees): round, each dragged anywhere along it;
        // elliptical, each half of one drags the x or z diameter it is nearest to alone
        sealed class HandleState
        {
            public readonly IChiselEllipsoidHandle[] outer = new IChiselEllipsoidHandle[4], inner = new IChiselEllipsoidHandle[4];
            public readonly IChiselEllipsoidHandle[] outerHalves = new IChiselEllipsoidHandle[8], innerHalves = new IChiselEllipsoidHandle[8];
            KeptWidth keptX, keptZ;

            // while an angle knob is dragged: whether the knobs show the other end each, and whether it went all the way
            // round when the drag started
            public bool knobsSwapped;
            public bool turning, turnedClosed;

            public void EndTurn() { knobsSwapped = false; turning = false; turnedClosed = false; }

            // while a side is dragged: how it was when the drag started
            public ChiselTorus sizeFrom;
            public bool        sizing;

            public HandleState(IChiselHandleAllocation handles, Vector3 normal)
            {
                for (int i = 0; i < 4; i++)
                {
                    outer[i] = handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: i * 90, angles: 90);
                    inner[i] = handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: i * 90, angles: 90);
                }
                for (int i = 0; i < 8; i++)
                {
                    outerHalves[i] = handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: i * 45, angles: 45);
                    innerHalves[i] = handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: i * 45, angles: 45);
                }
            }

            public void ResizeX(ref ChiselTorus settings, float diameter) { keptX.Resize(ref settings.outerDiameter,  ref settings.tubeWidth,  diameter); }
            public void ResizeZ(ref ChiselTorus settings, float diameter) { keptZ.Resize(ref settings.outerDiameterZ, ref settings.tubeWidthZ, diameter); }
        }

        // the side seen from above, x and z, of the quarter a curved piece is in, from +z towards +x (in the handles' degrees)
        static float2 QuarterSide(int quarter) => quarter switch { 0 => new float2(1, 1), 1 => new float2(1, -1), 2 => new float2(-1, -1), _ => new float2(-1, 1) };

        // Resizes the outside around a tube that stays as wide, or as wide as fits without a hole. One made narrower for that
        // gets its width back when there is room again, unless something else changed it or the outside: it is then neither as
        // it was resized last, nor as it was before that, which is where each step of a drag starts from
        struct KeptWidth
        {
            float outer, tube, wanted;
            float outerBefore, tubeBefore;

            public void Resize(ref float outerDiameter, ref float tubeWidth, float diameter)
            {
                if (diameter == outerDiameter)
                    return;
                if ((outerDiameter != outer || tubeWidth != tube) && (outerDiameter != outerBefore || tubeWidth != tubeBefore))
                    wanted = tubeWidth;
                outerBefore   = outerDiameter;
                tubeBefore    = tubeWidth;
                outerDiameter = outer = math.max(diameter, ChiselTorus.kMinTubeDiameter * 2);
                tubeWidth     = tube  = math.clamp(wanted, ChiselTorus.kMinTubeDiameter, outer * 0.5f);
            }
        }

        static float TubeWidth(float outerDiameter, float innerDiameter)
        {
            return math.clamp((outerDiameter - innerDiameter) * 0.5f, ChiselTorus.kMinTubeDiameter, outerDiameter * 0.5f);
        }

        // Round: the curved pieces of its outside and of its hole, each dragged anywhere along it, and the points in its hole:
        // without a hole there are no curved pieces there, and the points in its middle are dragged out
        bool CircleHandles(IChiselHandles handles, HandleState size, Vector3 center)
        {
            var outerDiameter = settings.outerDiameter;
            var innerDiameter = settings.InnerDiameter;
            var innerBefore   = innerDiameter;
            var focus = false;
            for (int q = 0; q < 4; q++)
            {
                var middle = center + ToVector(QuarterMiddle(QuarterSide(q)));
                handles.DoDraggableCircle(ref outerDiameter, middle, size.outer[q], "Outer Radius");
                focus |= handles.lastHandleHadFocus;
                handles.DoDraggableCircle(ref innerDiameter, middle, size.inner[q], "Inner Radius");
                focus |= handles.lastHandleHadFocus;
            }

            PointHandles(handles, ref innerDiameter, ref innerDiameter, center, Straight);
            if (innerDiameter != innerBefore)
                settings.tubeWidth = TubeWidth(settings.outerDiameter, innerDiameter);
            size.ResizeX(ref settings, outerDiameter);
            return focus;
        }

        // Elliptical: the curved pieces of its outside and of its hole, each half dragging the x or z diameter it is nearest
        // to alone, and the points in its hole
        bool EllipseHandles(IChiselHandles handles, HandleState size, Vector3 center)
        {
            var outer       = settings.OuterDiameters;
            var inner       = math.max(0, outer - (settings.TubeWidths * 2));
            var innerBefore = inner;
            var focus = DragHalves(handles, size.outerHalves, ref outer, center);
            focus |= DragHalves(handles, size.innerHalves, ref inner, center);
            PointHandles(handles, ref inner.x, ref inner.y, center, Straight);

            if (inner.x != innerBefore.x) settings.tubeWidth  = TubeWidth(settings.outerDiameter,  inner.x);
            if (inner.y != innerBefore.y) settings.tubeWidthZ = TubeWidth(settings.outerDiameterZ, inner.y);
            size.ResizeX(ref settings, outer.x);
            size.ResizeZ(ref settings, outer.y);
            return focus;
        }

        // Each half of a curved piece, from +z towards +x (in the handles' degrees): those next to x drag the x diameter,
        // those next to z the z one, from the middle of their quarter. While one has focus, its radius
        bool DragHalves(IChiselHandles handles, IChiselEllipsoidHandle[] halves, ref float2 diameters, Vector3 center)
        {
            var focus = false;
            for (int i = 0; i < 8; i++)
            {
                var side      = QuarterSide(i / 2);
                var middle    = center + ToVector(QuarterMiddle(side));
                var alongX    = i == 1 || i == 2 || i == 5 || i == 6;
                var axis      = alongX ? 0 : 1;
                var direction = alongX ? Vector3.right * side.x : Vector3.forward * side.y;
                var half      = halves[i];
                half.Center    = middle;
                half.Normal    = Vector3.up;
                half.DiameterX = diameters.x;
                half.DiameterZ = diameters.y;
                var diameter = diameters[axis];
                handles.DoSlider1DHandle(ref diameter, middle, direction, half);
                diameters[axis] = math.abs(diameter);
                if (!handles.lastHandleHadFocus)
                    continue;
                focus = true;
                var radius = diameters[axis] * 0.5f;
                handles.RenderDistanceMeasurement(middle, middle + direction * radius, radius, "Radius");
            }
            return focus;
        }

        static Vector3 ToVector(float2 flat) => new(flat.x, 0, flat.y);

        // Along its straight sides, the outlines of its outside and of its hole between the ends of its curved pieces,
        // drawn as those are: at the middle of its height, in front of and behind what is in the way. Not where it has no
        // straight sides, nor along a hole with no width across them
        void StraightEdges(IChiselHandles handles, Vector3 center)
        {
            var half      = Straight * 0.5f;
            var outer     = settings.OuterDiameters * 0.5f;
            var inner     = math.max(0, settings.OuterDiameters - settings.TubeWidths * 2) * 0.5f;
            var baseColor = handles.color;
            for (int ring = 0; ring < 2; ring++)
            {
                var radius = ring == 0 ? outer : inner;
                // along x, at its front and back; along z, at its sides
                var across = half + radius;
                for (int side = -1; side <= 1; side += 2)
                {
                    if (half.x > 0 && across.y > 0)
                        Edge(handles, baseColor, center + new Vector3(-half.x, 0, side * across.y), center + new Vector3(half.x, 0, side * across.y));
                    if (half.y > 0 && across.x > 0)
                        Edge(handles, baseColor, center + new Vector3(side * across.x, 0, -half.y), center + new Vector3(side * across.x, 0, half.y));
                }
            }
            handles.color = baseColor;
        }

        // as a curved piece's outline is drawn
        static void Edge(IChiselHandles handles, Color baseColor, Vector3 from, Vector3 to)
        {
            handles.color = handles.GetStateColor(baseColor, false, false);
            handles.DrawLine(from, to, lineMode: LineMode.ZTest, thickness: 1.0f);
            handles.color = handles.GetStateColor(baseColor, false, true);
            handles.DrawLine(from, to, lineMode: LineMode.NoZTest, thickness: 1.0f);
        }

        // The points at the ends of the hole's diameters, facing the middle of the torus, moved out by its straight sides.
        // Round, both diameters are the same one
        static void PointHandles(IChiselHandles handles, ref float diameterX, ref float diameterZ, Vector3 center, float2 straight)
        {
            var snapping = handles.moveSnappingSteps;
            PointHandle(handles, ref diameterX, center, Vector3.right,   straight.x, snapping.x);
            PointHandle(handles, ref diameterX, center, Vector3.left,    straight.x, snapping.x);
            PointHandle(handles, ref diameterZ, center, Vector3.forward, straight.y, snapping.z);
            PointHandle(handles, ref diameterZ, center, Vector3.back,    straight.y, snapping.z);
        }

        // dragged past the middle of its quarter it closes the hole
        static void PointHandle(IChiselHandles handles, ref float diameter, Vector3 center, Vector3 side, float straight, float snappingStep)
        {
            var point = center + side * ((diameter + straight) * 0.5f);
            if (handles.DoDirectionHandle(ref point, -side, snappingStep))
                diameter = math.max(0, Vector3.Dot(point - center, side) * 2 - straight);
        }
        #endregion
    }
}