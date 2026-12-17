using System.Collections.Generic;
using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>
    /// A region of one surface of a brush with a material of its own: an outline in the decal's XY plane, lying on the
    /// surface and reaching into it as deep as its size's Z. It keeps to its surface when the brush changes: its corners
    /// on the surface's edges stay on them. It takes the surface's texture coordinates, and is opaque, unless set
    /// otherwise. It can be extruded into a brush of its own (<see cref="ExtrudeIntoBrush"/>).
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [AddComponentMenu("Chisel/Polygon Decal")]
    [Icon(ChiselNodeComponent.kIconBasePath + "polygon_decal" + ChiselNodeComponent.kIconExtension)]
    public sealed class ChiselPolygonDecalComponent : ChiselDecalBaseComponent
    {
        public const string kNodeTypeName = "Polygon Decal";

        // How far a polygon decal reaches either side of its surface
        public const float kSurfaceDepth = 0.02f;

        [SerializeField] List<Vector2> polygon = new();
        // per corner of the polygon: the edge of its surface it is held on, if any
        [SerializeField] List<ChiselDecalCornerAnchor> anchors = new();

        public const string kPolygonName = nameof(polygon);

        public const string kNoSurfaceMessage     = "The shape isn't on a surface: set the brush it is drawn on";
        public const string kNoPolygonMessage     = "The shape has fewer than three corners, so it covers nothing";
        public const string kNoAreaMessage        = "The shape's corners lie on one line, so it covers nothing";
        public const string kCrossesItselfMessage = "The shape's outline crosses itself";

        public override void GetMessages(IChiselMessageHandler messages)
        {
            base.GetMessages(messages);
            if (!TryGetSurface(out _))
                messages.Warning(kNoSurfaceMessage);
            switch (Shape)
            {
                case ChiselPolygonShape.TooFewCorners: messages.Warning(kNoPolygonMessage); break;
                case ChiselPolygonShape.NoArea:        messages.Warning(kNoAreaMessage); break;
                case ChiselPolygonShape.CrossesItself: messages.Warning(kCrossesItselfMessage); break;
            }
        }

        public override bool DrawsNothing => base.DrawsNothing || !TryGetSurface(out _) || Shape != ChiselPolygonShape.Valid;

        /// <summary>It reaches no depth into its surface, or its outline, which is its box, is too small (a bad shape is
        /// warned about as that)</summary>
        public override bool HasNoSize
        {
            get
            {
                if (!IsASize(Settings.size.z))
                    return true;
                if (Shape != ChiselPolygonShape.Valid)
                    return false;
                var min = polygon[0];
                var max = min;
                foreach (var corner in polygon)
                {
                    min = Vector2.Min(min, corner);
                    max = Vector2.Max(max, corner);
                }
                return !IsASize(max.x - min.x) || !IsASize(max.y - min.y);
            }
        }

        // what Shape found, until the polygon changes
        [System.NonSerialized] ChiselPolygonShape shapeFound;
        [System.NonSerialized] bool               shapeKnown;

        /// <summary>Whether its polygon covers anything, and has an outline that doesn't cross itself</summary>
        public ChiselPolygonShape Shape
        {
            get
            {
                if (!shapeKnown)
                {
                    shapeFound = ChiselPolygonShapes.Check(polygon);
                    shapeKnown = true;
                }
                return shapeFound;
            }
        }

        // the polygon may have been changed in the inspector, or by an undo
        protected override void OnValidate()
        {
            shapeKnown = false;
            base.OnValidate();
        }

        protected override ChiselDecalSettings DefaultSettings
        {
            get
            {
                var settings = ChiselDecalSettings.Default;
                settings.transparent = false;
                settings.surfaceUVs  = true;
                settings.size        = new float3(1, 1, kSurfaceDepth * 2);
                return settings;
            }
        }

        /// <summary>Its outline, in the decal's XY plane, either way round</summary>
        public IReadOnlyList<Vector2> Polygon => polygon;

        public void SetPolygon(IEnumerable<Vector2> points)
        {
            polygon.Clear();
            if (points != null)
                polygon.AddRange(points);
            shapeKnown = false;
            AnchorCorners();
            ChiselDecalManager.SetDirty(this);
        }

        /// <summary>The surface it is drawn on: its first target (see <see cref="ChiselDecalBaseComponent.Targets"/>)</summary>
        public bool TryGetSurface(out ChiselDecalSurfaceTarget surface)
        {
            var targets = Targets;
            surface = targets.Count > 0 ? targets[0] : default;
            return surface.brush != null;
        }

        /// <summary>The edge of its surface a corner is held on (see <see cref="ChiselSurfaceShapes"/>)</summary>
        public ChiselDecalCornerAnchor AnchorOf(int corner)
        {
            return corner >= 0 && corner < anchors.Count ? anchors[corner] : ChiselDecalCornerAnchor.None;
        }

        // Every corner that lies on an edge of its surface is held on it; the others are held nowhere
        void AnchorCorners()
        {
            anchors.Clear();
            var plane = default(Plane);
            var outline = new List<Vector3>();
            var onSurface = TryGetSurface(out var surface) &&
                            ChiselSurfaceShapes.SurfaceOutline(surface.brush, surface.surfaceIndex, outline, out plane);
            foreach (var corner in polygon)
                anchors.Add(onSurface ? ChiselSurfaceShapes.AnchorOf(outline, plane.ClosestPointOnPlane(transform.TransformPoint(corner)))
                                      : ChiselDecalCornerAnchor.None);
        }

        /// <summary>
        /// The decal made into a brush on its surface, with the decal's material: extruded height out of the surface
        /// (adding), or into it for a negative height (subtracting). The brush comes right after the decal's brush, so it
        /// adds to or cuts into it. The decal is left as it is. Null when it isn't on a brush.
        /// </summary>
        public ChiselExtrudedShapeComponent ExtrudeIntoBrush(float height)
        {
            if (polygon.Count < 3 || !(Mathf.Abs(height) > 1e-5f))
                return null;
            var brush = TryGetSurface(out var surface) ? surface.brush :
                        transform.parent ? transform.parent.GetComponent<ChiselNodeComponent>() : null;
            if (brush == null)
                return null;

            // where its surface has it now, extruded along the surface's normal
            var corners  = new List<Vector2>(polygon.Count);
            ChiselSurfaceShapes.Resolve(this, out var onSurface, corners);
            var outline  = new List<Vector3>(corners.Count);
            foreach (var corner in corners)
                outline.Add(onSurface.MultiplyPoint3x4(corner));
            return ChiselFaceExtrusion.ExtrudeOutline(brush.transform, outline, onSurface.GetColumn(3), -onSurface.GetColumn(2).normalized,
                                                      onSurface.GetColumn(1), height, Material);
        }

        /// <summary>How far a brush <see cref="ExtrudeIntoBrush"/> made reaches out of its surface (see
        /// <see cref="ChiselFaceExtrusion.SetHeight"/>)</summary>
        public static void SetExtrusionHeight(ChiselExtrudedShapeComponent extruded, float height) => ChiselFaceExtrusion.SetHeight(extruded, height);

        /// <summary>
        /// A polygon decal drawn on a surface: a child of its brush, limited to that surface, lying on the surface's plane
        /// and projecting into it. outline is in world space, on the surface, either way round; worldNormal is the
        /// surface's, and worldRight the direction in it the decal's X takes (the surface's grid's; zero: along the
        /// outline's first edge). Null for an outline of fewer than three points, or when nothing may be added to the brush
        /// (<see cref="ChiselEditability.TryCreateGameObject"/>).
        /// </summary>
        public static ChiselPolygonDecalComponent CreateOnSurface(ChiselNodeComponent brush, int surfaceIndex, Material material,
                                                                  Vector3 worldNormal, IReadOnlyList<Vector3> outline, Vector3 worldRight = default,
                                                                  string undoName = "Create Polygon Decal")
        {
            if (brush == null || outline == null || outline.Count < 3 || worldNormal.sqrMagnitude < 1e-12f)
                return null;
            var normal = worldNormal.normalized;
            var center = Vector3.zero;
            foreach (var point in outline)
                center += point;
            center /= outline.Count;
            var right = worldRight.sqrMagnitude > 1e-12f ? worldRight : outline[1] - outline[0];
            right -= normal * Vector3.Dot(right, normal);
            if (right.sqrMagnitude < 1e-12f)
                right = Vector3.Cross(normal, Mathf.Abs(normal.x) < 0.9f ? Vector3.right : Vector3.up);
            var up = Vector3.Cross(-normal, right.normalized);

            var gameObject = ChiselEditability.TryCreateGameObject(kNodeTypeName, brush.transform, undoName);
            if (!gameObject)
                return null;
            gameObject.transform.SetPositionAndRotation(center, Quaternion.LookRotation(-normal, up));
            var decal = (ChiselPolygonDecalComponent)ChiselEditability.TryAddComponent(gameObject, typeof(ChiselPolygonDecalComponent));
            decal.Material = material;
            decal.Settings = decal.DefaultSettings;
            decal.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = brush, surfaceIndex = surfaceIndex } });
            var toDecal = gameObject.transform.worldToLocalMatrix;
            var corners = new List<Vector2>(outline.Count);
            foreach (var point in outline)
                corners.Add(toDecal.MultiplyPoint3x4(point));
            decal.SetPolygon(corners);
            return decal;
        }
    }
}
