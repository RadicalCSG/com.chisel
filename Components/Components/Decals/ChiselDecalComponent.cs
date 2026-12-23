using System;
using System.Collections.Generic;
using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>A surface a decal is limited to: a surface of a brush, as its surface array numbers them.</summary>
    [Serializable]
    public struct ChiselDecalSurfaceTarget
    {
        public const int kAllSurfaces = ChiselDecalTarget.kAllSurfaces;

        /// <summary>The component that makes the brush, such as a <see cref="ChiselBrushComponent"/>.</summary>
        public ChiselNodeComponent brush;

        /// <summary>The brush's surface, or <see cref="kAllSurfaces"/> for all of them.</summary>
        public int surfaceIndex;

        /// <summary>Which of the generator's brushes has the surface (a step of stairs); not valid: the first that has it</summary>
        public ChiselPartReference part;

        /// <summary>Which of the brush's polygons with the surface it is, plus one: brushes have several faces with the
        /// same surface (a rail's inside and outside); 0: the first that has it</summary>
        public int polygon;

        /// <summary>For a side of a generator with a side for each side of its 2D shape: the id of the point that side starts
        /// at, by which it is found when points are added or taken out; 0: not one, or not looked up yet</summary>
        [HideInInspector] public int side;

        /// <summary>The id of the point before <see cref="side"/>, whose side takes its place once that point is gone</summary>
        [HideInInspector] public int sideBefore;

        /// <summary>Finds the surface again when it is a side of a 2D shape whose points changed. Whether it has another
        /// number now</summary>
        public bool FollowSide()
        {
            if (surfaceIndex == kAllSurfaces || brush is not IChiselShapeSides shaped || shaped.SideIDs is not { Length: > 0 } sides)
                return false;
            var firstSide = shaped.FirstSideSurface;
            if (side == 0)
            {
                var place = surfaceIndex - firstSide;
                if (place >= 0 && place < sides.Length)
                    Remember(shaped.Shape, sides[place]);
                return false;
            }
            var now = Array.IndexOf(sides, side);
            if (now >= 0)
                Remember(shaped.Shape, side);
            else
                // still known by its own point, which undo can bring back
                now = Array.IndexOf(sides, sideBefore);
            if (now < 0 || firstSide + now == surfaceIndex)
                return false;
            surfaceIndex = firstSide + now;
            // its polygons are other ones too
            polygon      = 0;
            return true;
        }

        void Remember(Curve2D shape, int id)
        {
            side = id;
            var points = shape?.controlPoints;
            var point  = points == null ? -1 : Array.FindIndex(points, p => p.id == id);
            if (point < 0)
                return;
            var outline = shape.OutlineOf(point);
            var start   = shape.OutlineStart(outline);
            sideBefore  = points[point > start ? point - 1 : shape.OutlineEnd(outline) - 1].id;
        }

        /// <summary>The polygon it was given, when the brush has it with the surface; otherwise -1</summary>
        public readonly int PolygonIn(ref BrushMeshBlob mesh)
        {
            var index = polygon - 1;
            if (index < 0 || index >= mesh.polygons.Length || mesh.polygons[index].descriptionIndex != surfaceIndex)
                return -1;
            return index;
        }
    }

    /// <summary>
    /// A decal: a box that draws its material onto every surface of a Chisel model it reaches, except surfaces that
    /// face away from the box's center, or (a trim decal) an image laid on the edge between two surfaces. The image is
    /// projected along the box's forward (+Z) axis. A transparent decal is drawn over the surfaces; an opaque one
    /// replaces them where it covers them.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [AddComponentMenu("Chisel/Decal")]
    [Icon(ChiselNodeComponent.kIconBasePath + "decal" + ChiselNodeComponent.kIconExtension)]
    public sealed class ChiselDecalComponent : ChiselDecalBaseComponent
    {
        public const string kNodeTypeName = "Decal";

        [SerializeField] ChiselDecalShape shape = ChiselDecalShape.Box;
        [SerializeField] ChiselTrimFill trimFill = ChiselTrimFill.Repeat;
        [SerializeField] bool trimMirror = false;
        [SerializeField] int imageTile = 0;

        // Per pair of targets, the edge a trim decal lies on: the edge's number along the first surface's outline, times
        // two, plus one when it is the second surface's; -1 (or missing) to find it from where the decal is
        [SerializeField] List<int> trimEdges = new();

        // The line a trim decal's first edge lay on at its last update, in world space: of two surfaces' edges, the trim
        // keeps to this one while the decal is on it (so dragging it past where another edge starts doesn't jump)
        [NonSerialized] internal bool    hasTrimLine;
        [NonSerialized] internal Vector3 trimLinePoint, trimLineDirection;

        public const string kShapeName      = nameof(shape);
        public const string kTrimFillName   = nameof(trimFill);
        public const string kTrimMirrorName = nameof(trimMirror);
        public const string kImageTileName  = nameof(imageTile);

        public const string kTrimNeedsTwoMessage = "A trim decal lies on the edge between two surfaces: put it on one with Pick Edge";
        public const string kTrimNoEdgeMessage   = "The trim's surfaces don't meet in an edge, so it draws nothing";

        // the last update found its surfaces share no edge (ChiselDecalManager); false when it didn't look
        [NonSerialized] internal bool trimEdgeMissing;

        public override void GetMessages(IChiselMessageHandler messages)
        {
            base.GetMessages(messages);
            // its edges are its targets in pairs
            if (shape == ChiselDecalShape.Trim && TargetList.Count < 2)
                messages.Warning(kTrimNeedsTwoMessage);
            if (TrimEdgeMissing)
                messages.Warning(kTrimNoEdgeMessage);
        }

        public override bool DrawsNothing => base.DrawsNothing || (shape == ChiselDecalShape.Trim && (TargetList.Count < 2 || TrimEdgeMissing));

        /// <summary>A trim decal on two surfaces that, in the model's last update, shared no edge</summary>
        public bool TrimEdgeMissing => shape == ChiselDecalShape.Trim && TargetList.Count >= 2 && !HasNoSize && trimEdgeMissing;

        /// <summary>A trim's image has no length or height (its depth comes from its height); a box decal, any side</summary>
        public override bool HasNoSize => shape == ChiselDecalShape.Trim ? !ChiselTrimDecals.HasSize(Settings.size) : base.HasNoSize;

        /// <summary>Its settings; whether it replaces its surface is its material's, not its own</summary>
        public override ChiselDecalSettings Settings
        {
            get
            {
                var settings = base.Settings;
                var metadata = Material != null ? Material.GetMetadataOfType<ChiselSurfaceMetadata>() : null;
                settings.transparent = metadata == null || !metadata.DecalsReplaceSurface;
                return settings;
            }
            set
            {
                value.transparent = true;
                base.Settings = value;
            }
        }

        /// <summary>A box decal projects through its box; a trim decal lies on the edge between its first two targets
        /// (size.x: the image's length along the edge, size.y: its height across both surfaces), and its transform isn't used.</summary>
        public ChiselDecalShape Shape
        {
            get => shape;
            set { if (shape == value) return; shape = value; ChiselDecalManager.SetDirty(this); }
        }

        /// <summary>How a trim decal fills its edge: the whole edge (Stretch, Repeat, Fit), or one image at the decal (Single)</summary>
        public ChiselTrimFill TrimFill
        {
            get => trimFill;
            set { if (trimFill == value) return; trimFill = value; ChiselDecalManager.SetDirty(this); }
        }

        /// <summary>The tile of the material's hotspot layout the image is (a trim sheet's image), 0 for the whole texture</summary>
        public int ImageTile
        {
            get => imageTile;
            set { if (imageTile == value) return; imageTile = value; ChiselDecalManager.SetDirty(this); }
        }

        /// <summary>The part of the texture the image is, in texture coordinates: all of it, or its tile's bounds</summary>
        public Rect ImageRect => ImageRectOf(Material, imageTile);

        internal static readonly Rect kWholeTexture = new(0, 0, 1, 1);

        /// <summary>Whether UV Scale and UV Offset move its image. A hotspot tile can only be repeated by cutting the decal
        /// into pieces, which only an orthographic box is; a trim's fill and length say how often it repeats there.</summary>
        public bool UsesUVScale => (shape == ChiselDecalShape.Box && Settings.projection == ChiselDecalProjection.Orthographic) ||
                                    ImageRect == kWholeTexture;

        /// <summary>A tile's bounds in a material's hotspot layout, in texture coordinates; the whole texture without one</summary>
        public static Rect ImageRectOf(Material material, int tile)
        {
            var whole = kWholeTexture;
            if (tile == 0 || material == null)
                return whole;
            var metadata = material.GetMetadataOfType<ChiselSurfaceMetadata>();
            var layout   = metadata != null ? metadata.hotspotLayout : null;
            if (layout == null || layout.size.x <= 0 || layout.size.y <= 0)
                return whole;
            var index = layout.IndexOfTile(tile);
            var points = index >= 0 ? layout.tiles[index].points : null;
            if (points == null || points.Length == 0)
                return whole;
            var min = points[0];
            var max = points[0];
            foreach (var point in points)
            {
                min = Vector2Int.Min(min, point);
                max = Vector2Int.Max(max, point);
            }
            // the layout's rows run down from the top, texture coordinates up from the bottom
            var size = (Vector2)layout.size;
            return new Rect(min.x / size.x, (size.y - max.y) / size.y, (max.x - min.x) / size.x, (max.y - min.y) / size.y);
        }

        /// <summary>What a new decal of a material starts from (its metadata's decal defaults), made valid</summary>
        public static ChiselDecalDefaults DefaultsOf(Material material)
        {
            var metadata = material != null ? material.GetMetadataOfType<ChiselSurfaceMetadata>() : null;
            return (metadata != null ? metadata.decalDefaults : ChiselDecalDefaults.Default).Valid();
        }

        /// <summary>An image's width over its height: its tile's in the material's layout, or the whole texture's; 1
        /// when there's nothing to tell</summary>
        public static float ImageAspectOf(Material material, int tile)
        {
            if (material == null)
                return 1;
            var rect     = ImageRectOf(material, tile);
            var metadata = material.GetMetadataOfType<ChiselSurfaceMetadata>();
            var layout   = metadata != null ? metadata.hotspotLayout : null;
            var mainTexture = ChiselTextureScale.MainTextureOf(material);
            Vector2 size;
            if (tile != 0 && layout != null && layout.size.x > 0 && layout.size.y > 0)
                size = layout.size;
            else if (mainTexture != null)
                size = new Vector2(mainTexture.width, mainTexture.height);
            else
                size = Vector2.one;
            var width  = rect.width  * size.x;
            var height = rect.height * size.y;
            return (width > 0 && height > 0) ? width / height : 1;
        }

        /// <summary>
        /// Its shape, projection, reach, trim fill and size set from its material's decal defaults, the size
        /// following its image's aspect; how deep a box or trim reaches is kept
        /// </summary>
        public void ApplyMaterialDefaults()
        {
            var defaults = DefaultsOf(Material);
            shape    = defaults.shape;
            trimFill = defaults.trimFill;
            var s = Settings;
            if (defaults.shape != ChiselDecalShape.Trim)
                s.projection = defaults.projection;
            s.reach       = defaults.reach;
            s.size        = defaults.SizeFor(ImageAspectOf(Material, imageTile), s.size.z);
            Settings = s;
            ChiselDecalManager.SetDirty(this);
        }

        /// <summary>The image's lower half on both surfaces, mirrored across the edge, instead of its upper half on the second</summary>
        public bool TrimMirror
        {
            get => trimMirror;
            set { if (trimMirror == value) return; trimMirror = value; ChiselDecalManager.SetDirty(this); }
        }

        // A box decal's first target is the surface it is limited to (none: every surface it reaches); a trim decal's
        // targets are pairs of surfaces, an edge each
        protected override void OnTargetsSet()
        {
            trimEdges.Clear();
            hasTrimLine = false;
        }

        /// <summary>The edge a trim decal's pair of targets lies on: its number along the first surface's outline (the
        /// second's, with onSecond); -1 when it is found from where the decal is</summary>
        public int TrimEdgeOf(int pair, out bool onSecond)
        {
            var code = pair >= 0 && pair < trimEdges.Count ? trimEdges[pair] : -1;
            onSecond = code >= 0 && (code & 1) != 0;
            return code < 0 ? -1 : code >> 1;
        }

        /// <summary>Whether the decal is on every brush of its first target's part (a box decal on every step), or only its own</summary>
        public bool OnEveryPart
        {
            get => TargetList.Count > 0 && TargetList[0].part.valid && TargetList[0].part.all;
            set
            {
                if (TargetList.Count == 0 || !TargetList[0].part.valid || TargetList[0].part.all == value)
                    return;
                var target = TargetList[0];
                target.part.all = value;
                TargetList[0] = target;
                ChiselDecalManager.SetDirty(this);
            }
        }

        /// <summary>The part of the decal's first target, and of every target on that same brush (a trim's two surfaces),
        /// counted from the start or from the end of its role: the same brush now, and the one that place is when the
        /// generator gets more or fewer of them</summary>
        public void CountPartFrom(bool fromEnd)
        {
            if (TargetList.Count == 0 || !TargetList[0].part.valid || TargetList[0].brush is not ChiselGeneratorComponent generator)
                return;
            var first = TargetList[0];
            var count = ChiselGeneratorParts.CountOf(generator, first.part.role);
            var changed = false;
            for (int i = 0; i < TargetList.Count; i++)
            {
                var target = TargetList[i];
                if (target.brush != first.brush || !target.part.valid || target.part.role != first.part.role ||
                    target.part.index != first.part.index || target.part.fromEnd != first.part.fromEnd)
                    continue;
                var counted = ChiselGeneratorParts.CountedFrom(target.part, fromEnd, count);
                if (counted.Equals(target.part))
                    continue;
                target.part = counted;
                TargetList[i]  = target;
                changed = true;
            }
            if (changed)
                ChiselDecalManager.SetDirty(this);
        }

        /// <summary>The edge the first pair of targets lies on (see <see cref="TrimEdgeOf"/>)</summary>
        public void SetTrimEdge(bool onSecond, int edgeIndex)
        {
            if (trimEdges.Count == 0)
                trimEdges.Add(-1);
            trimEdges[0] = edgeIndex < 0 ? -1 : edgeIndex * 2 + (onSecond ? 1 : 0);
            ChiselDecalManager.SetDirty(this);
        }

        /// <summary>Adds an edge to a trim decal's chain: a pair of targets and the edge they lie on. False, and nothing
        /// added, when the chain already has that edge of that surface.</summary>
        public bool AddTrimEdge(ChiselDecalSurfaceTarget a, ChiselDecalSurfaceTarget b, bool onSecond, int edgeIndex)
        {
            var pair = TargetList.Count / 2;
            var code = edgeIndex < 0 ? -1 : edgeIndex * 2 + (onSecond ? 1 : 0);
            var owner = onSecond ? b : a;
            for (int p = 0; p < pair && code >= 0; p++)
            {
                var existing = TrimEdgeOf(p, out var existingOnSecond);
                var existingOwner = TargetList[p * 2 + (existingOnSecond ? 1 : 0)];
                if (existing == edgeIndex && existingOwner.brush == owner.brush && existingOwner.surfaceIndex == owner.surfaceIndex &&
                    existingOwner.polygon == owner.polygon)
                    return false;
            }
            TargetList.RemoveRange(pair * 2, TargetList.Count - pair * 2);
            TargetList.Add(a);
            TargetList.Add(b);
            while (trimEdges.Count < pair)
                trimEdges.Add(-1);
            trimEdges.RemoveRange(pair, trimEdges.Count - pair);
            trimEdges.Add(code);
            ChiselDecalManager.SetDirty(this);
            return true;
        }

        public ChiselDecalProjection Projection
        {
            get => Settings.projection;
            set { var s = Settings; s.projection = value; Settings = s; }
        }

        public float FieldOfView
        {
            get => Settings.fieldOfView;
            set { var s = Settings; s.fieldOfView = value; Settings = s; }
        }

        // The corners of the volume in the decal's own space: the near face, then the far face, each counter
        // clockwise from its lower left.
        public void GetCorners(Vector3[] corners)
        {
            var settings = Settings;
            var size   = (float3)math.abs(settings.size);
            var center = settings.center;
            var half   = size * 0.5f;
            var nearZ  = center.z - half.z;
            var farZ   = center.z + half.z;
            float2 nearExtent = half.xy, farExtent = half.xy;
            if (settings.projection == ChiselDecalProjection.Perspective &&
                settings.fieldOfView >= ChiselDecalSettings.kMinFieldOfView &&
                settings.fieldOfView <= ChiselDecalSettings.kMaxFieldOfView)
            {
                var focal = half.y / math.tan(math.radians(settings.fieldOfView) * 0.5f);
                var apexZ = center.z - focal;
                nearZ = math.max(nearZ, apexZ + focal * 1e-3f);
                nearExtent = half.xy * ((nearZ - apexZ) / focal);
                farExtent  = half.xy * ((farZ - apexZ) / focal);
            }
            corners[0] = new Vector3(center.x - nearExtent.x, center.y - nearExtent.y, nearZ);
            corners[1] = new Vector3(center.x + nearExtent.x, center.y - nearExtent.y, nearZ);
            corners[2] = new Vector3(center.x + nearExtent.x, center.y + nearExtent.y, nearZ);
            corners[3] = new Vector3(center.x - nearExtent.x, center.y + nearExtent.y, nearZ);
            corners[4] = new Vector3(center.x - farExtent.x,  center.y - farExtent.y,  farZ);
            corners[5] = new Vector3(center.x + farExtent.x,  center.y - farExtent.y,  farZ);
            corners[6] = new Vector3(center.x + farExtent.x,  center.y + farExtent.y,  farZ);
            corners[7] = new Vector3(center.x - farExtent.x,  center.y + farExtent.y,  farZ);
        }
    }
}
