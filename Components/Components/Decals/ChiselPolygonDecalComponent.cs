using System.Collections.Generic;
using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>
    /// A region of one surface of a brush with a material of its own: a 2D shape in the decal's XY plane, lying on the
    /// surface and reaching into it as deep as its size's Z. It keeps to its surface when the brush changes: its points
    /// on the surface's edges stay on them. It takes the surface's texture coordinates, and is opaque, unless set
    /// otherwise. It can be extruded into a brush of its own (<see cref="ExtrudeIntoBrush"/>).
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [AddComponentMenu("Chisel/Polygon Decal")]
    [Icon(ChiselNodeComponent.kIconBasePath + "polygon_decal" + ChiselNodeComponent.kIconExtension)]
    public sealed partial class ChiselPolygonDecalComponent : ChiselDecalBaseComponent, IChiselHasShape
    {
        public const string kNodeTypeName = "Polygon Decal";

        // How far a polygon decal reaches either side of its surface
        public const float kSurfaceDepth = 0.02f;

        public const int kDefaultCurveSegments = 8;

        [SerializeField] Curve2D shape = new(true);
        // how many parts its curved sides and rounded corners are cut into
        [SerializeField, Min(1)] int curveSegments = kDefaultCurveSegments;
        // per point of the shape: the edge of its surface it is held on, if any
        [SerializeField] List<ChiselDecalCornerAnchor> anchors = new();

        public const string kShapeName         = nameof(shape);
        public const string kCurveSegmentsName = nameof(curveSegments);

        public const string kNoSurfaceMessage     = "The shape isn't on a surface: set the brush it is drawn on";
        public const string kNoPolygonMessage     = "The shape has fewer than three corners, so it covers nothing";
        public const string kNoAreaMessage        = "The shape has no area, so it covers nothing";

        public override void GetMessages(IChiselMessageHandler messages)
        {
            base.GetMessages(messages);
            if (!TryGetSurface(out _))
                messages.Warning(kNoSurfaceMessage);
            switch (Validity)
            {
                case ChiselPolygonShape.TooFewCorners: messages.Warning(kNoPolygonMessage); break;
                case ChiselPolygonShape.NoArea:        messages.Warning(kNoAreaMessage); break;
            }
        }

        public override bool DrawsNothing => base.DrawsNothing || !TryGetSurface(out _) || Validity != ChiselPolygonShape.Valid;

        /// <summary>It reaches no depth into its surface, or its shape, which is its box, is too small (a bad shape is
        /// warned about as that)</summary>
        public override bool HasNoSize
        {
            get
            {
                if (!IsASize(Settings.size.z))
                    return true;
                return Validity == ChiselPolygonShape.Valid && (!IsASize(shapeBounds.width) || !IsASize(shapeBounds.height));
            }
        }

        // what Validity found, until the shape changes
        [System.NonSerialized] ChiselPolygonShape validity;
        [System.NonSerialized] Rect               shapeBounds;
        [System.NonSerialized] bool               validityKnown;

        /// <summary>Whether its shape covers anything</summary>
        public ChiselPolygonShape Validity
        {
            get
            {
                if (!validityKnown)
                {
                    validity      = ChiselPolygonShapes.Check(shape, curveSegments, out shapeBounds);
                    validityKnown = true;
                }
                return validity;
            }
        }

        /// <summary>Another number after every change of its shape or curve segments</summary>
        internal int ShapeVersion { get; private set; } = 1;

        void ShapeChanged()
        {
            ShapeVersion++;
            validityKnown = false;
        }

        // the shape may have been changed in the inspector, or by an undo
        protected override void OnValidate()
        {
            shape ??= new Curve2D(true);
            shape.Validate();
            curveSegments = Mathf.Max(1, curveSegments);
            ShapeChanged();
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

        /// <summary>Its shape as it was last set, in the decal's XY plane. Its points on the surface's edges may have moved
        /// with those since</summary>
        internal Curve2D StoredShape => shape;

        /// <summary>
        /// The region it covers, in the decal's XY plane, where its surface has it now: its points on the surface's edges
        /// follow those. Set, the points that lie on an edge of the surface are held on it, and it is closed. Not changed
        /// where it is: a changed shape is set.
        /// </summary>
        public Curve2D Shape
        {
            get => ChiselSurfaceShapes.ShapeOf(this);
            set
            {
                // its own: undo changes it where it is
                shape = value != null ? new Curve2D(value) { closed = true } : new Curve2D(true);
                ShapeChanged();
                AnchorCorners();
                ChiselDecalManager.SetDirty(this);
            }
        }

        /// <summary>How many parts its curved sides and rounded corners are cut into</summary>
        public int CurveSegments
        {
            get => curveSegments;
            set
            {
                value = Mathf.Max(1, value);
                if (curveSegments == value)
                    return;
                curveSegments = value;
                ShapeChanged();
                ChiselDecalManager.SetDirty(this);
            }
        }

        /// <summary>Sets its shape to one outline with straight sides, either way round</summary>
        public void SetPolygon(IEnumerable<Vector2> points)
        {
            var corners = new List<CurveControlPoint2D>();
            if (points != null)
            {
                foreach (var point in points)
                    corners.Add(new CurveControlPoint2D(point));
            }
            Shape = new Curve2D(true, corners.ToArray());
        }

        /// <summary>The surface it is drawn on: its first target (see <see cref="ChiselDecalBaseComponent.Targets"/>)</summary>
        public bool TryGetSurface(out ChiselDecalSurfaceTarget surface)
        {
            var targets = Targets;
            surface = targets.Count > 0 ? targets[0] : default;
            return surface.brush != null;
        }

        /// <summary>The edge of its surface a point of its shape is held on (see <see cref="ChiselSurfaceShapes"/>)</summary>
        public ChiselDecalCornerAnchor AnchorOf(int corner)
        {
            return corner >= 0 && corner < anchors.Count ? anchors[corner] : ChiselDecalCornerAnchor.None;
        }

        // Every point that lies on an edge of its surface is held on it; the others are held nowhere
        void AnchorCorners()
        {
            anchors.Clear();
            var plane = default(Plane);
            var outline = new List<Vector3>();
            var onSurface = TryGetSurface(out var surface) &&
                            ChiselSurfaceShapes.SurfaceOutline(surface.brush, surface.surfaceIndex, outline, out plane);
            foreach (var point in shape.controlPoints)
                anchors.Add(onSurface ? ChiselSurfaceShapes.AnchorOf(outline, plane.ClosestPointOnPlane(transform.TransformPoint(point.position)))
                                      : ChiselDecalCornerAnchor.None);
        }

        /// <summary>
        /// The decal made into a brush on its surface, with the decal's material: extruded height out of the surface
        /// (adding), or into it for a negative height (subtracting). The brush comes right after the decal's brush, so it
        /// adds to or cuts into it. The decal is left as it is. Null when it isn't on a brush.
        /// </summary>
        public ChiselExtrudedShapeComponent ExtrudeIntoBrush(float height)
        {
            if (shape.controlPoints.Length < 3 || !(Mathf.Abs(height) > 1e-5f))
                return null;
            var brush = TryGetSurface(out var surface) ? surface.brush :
                        transform.parent ? transform.parent.GetComponent<ChiselNodeComponent>() : null;
            if (brush == null)
                return null;

            // where its surface has it now, extruded along the surface's normal
            ChiselSurfaceShapes.Resolve(this, out var onSurface, out var resolved);
            return ChiselFaceExtrusion.ExtrudeShape(brush.transform, resolved, onSurface, height, Material, curveSegments: curveSegments);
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
