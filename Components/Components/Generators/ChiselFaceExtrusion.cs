using System.Collections.Generic;
using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>
    /// An outline on a surface made into a brush: extruded out of the surface it adds, pushed into it it cuts (see
    /// <see cref="ChiselModelComponent.OperationOutOfSurface"/>). Used for a brush's face and for a shape drawn on a surface.
    /// </summary>
    public static class ChiselFaceExtrusion
    {
        // closer to the surface than this an extrusion is flat, and makes nothing
        public const float kMinHeight = 1e-5f;

        /// <summary>
        /// A face of a brush (one polygon of it; node is the component the brush is of) pulled out along direction, the
        /// side of the face it is seen from, or pushed in against it for a negative height: a new extruded shape of the
        /// face's outline, right after node. The face's brush is left as it is. Null when it would be flat, or the brush
        /// has no such face. With an operation it has that one, whichever way it goes (<see cref="SetHeight"/>).
        /// </summary>
        public static ChiselExtrudedShapeComponent Extrude(ChiselNodeComponent node, CSGTreeBrush brush, int polygonIndex, Vector3 direction, float height,
                                                           CSGOperationType? operation = null)
        {
            if (node == null || !(Mathf.Abs(height) > kMinHeight) || direction.sqrMagnitude < 1e-12f)
                return null;
            var outline = new List<Vector3>();
            if (!ChiselSurfaceShapes.PolygonOutline(node, brush, polygonIndex, outline, out _))
                return null;

            // its frame in the middle of the face, along the face's first edge
            var normal = direction.normalized;
            var center = Vector3.zero;
            foreach (var corner in outline)
                center += corner;
            center /= outline.Count;
            var forward = Vector3.ProjectOnPlane(outline[1] - outline[0], normal);
            if (forward.sqrMagnitude < 1e-12f)
                forward = Vector3.ProjectOnPlane(Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.forward, normal);
            return ExtrudeOutline(node.transform, outline, center, normal, forward, height, operation: operation);
        }

        /// <summary>
        /// An outline in the world, on the plane through origin with that normal, made into an extruded shape: its frame
        /// at origin, its Y along the normal and its Z along forward, height out of the plane (into it below zero). It comes
        /// right after <paramref name="after"/>, so it adds to or cuts into what that is; its surfaces get material, when
        /// given. Null for fewer than three corners.
        /// </summary>
        public static ChiselExtrudedShapeComponent ExtrudeOutline(Transform after, IReadOnlyList<Vector3> outline, Vector3 origin, Vector3 normal, Vector3 forward,
                                                                  float height, Material material = null, CSGOperationType? operation = null)
        {
            if (after == null || outline == null || outline.Count < 3)
                return null;
            var frame   = Matrix4x4.TRS(origin, Quaternion.LookRotation(forward, normal), Vector3.one);
            var toFrame = frame.inverse;
            var points  = new CurveControlPoint2D[outline.Count];
            var twiceArea = 0.0f;
            for (int i = 0; i < outline.Count; i++)
            {
                var local = toFrame.MultiplyPoint3x4(outline[i]);
                points[i] = new CurveControlPoint2D(local.x, local.z);
            }
            for (int i = 0; i < points.Length; i++)
            {
                var a = points[i].position;
                var b = points[(i + 1) % points.Length].position;
                twiceArea += a.x * b.y - b.x * a.y;
            }
            // the same way round whichever way the outline goes
            if (twiceArea < 0)
                System.Array.Reverse(points);
            return Extrude(after, new Curve2D(points), frame, height, material, operation);
        }

        /// <summary>
        /// A 2D shape in the XY plane of a surface's frame, whose Z goes into the surface, made into an extruded shape as
        /// <see cref="ExtrudeOutline"/> makes one of an outline, with its curves cut into curveSegments. Null for a shape of
        /// fewer than three points.
        /// </summary>
        public static ChiselExtrudedShapeComponent ExtrudeShape(Transform after, Curve2D shape, Matrix4x4 surfaceFrame, float height, Material material = null,
                                                                CSGOperationType? operation = null, int curveSegments = ChiselPolygonDecalComponent.kDefaultCurveSegments)
        {
            if (after == null || shape?.controlPoints == null || shape.controlPoints.Length < 3)
                return null;
            // the extruded shape has its shape's X and Y along its X and Z, its Y out of the surface, and no scale
            var frame = Matrix4x4.TRS(surfaceFrame.GetColumn(3), Quaternion.LookRotation(surfaceFrame.GetColumn(1), -surfaceFrame.GetColumn(2)), Vector3.one);
            var turn  = Matrix4x4.Rotate(Quaternion.LookRotation(Vector3.down, Vector3.forward));
            var inFrame  = turn.inverse * frame.inverse * surfaceFrame;
            var extruded = Extrude(after, shape.Transformed(inFrame), frame, height, material, operation);
            if (extruded == null)
                return null;
            extruded.definition.settings.curveSegments = curveSegments;
            extruded.OnValidate();
            extruded.ClearHashes();
            return extruded;
        }

        static ChiselExtrudedShapeComponent Extrude(Transform after, Curve2D shape, Matrix4x4 frame, float height, Material material, CSGOperationType? operation)
        {
            var parent   = after.parent;
            var extruded = ChiselComponentFactory.Create(typeof(ChiselExtrudedShapeComponent), ChiselExtrudedShapeComponent.kNodeTypeName,
                                                         parent, frame) as ChiselExtrudedShapeComponent;
            if (extruded == null)
                return null;
            if (parent == after.parent)
                extruded.transform.SetSiblingIndex(after.GetSiblingIndex() + 1);
            extruded.definition.Reset();
            extruded.SurfaceDefinition?.Reset();
            extruded.definition.path  = new ChiselPath(ChiselPath.Default);
            extruded.definition.shape = shape;
            SetHeight(extruded, height, operation);
            if (material != null && extruded.SurfaceDefinition?.surfaces != null)
            {
                foreach (var surface in extruded.SurfaceDefinition.surfaces)
                    surface.SetMaterial(material);
            }
            extruded.ResetTreeNodes();
            return extruded;
        }

        /// <summary>How far a brush made by extruding reaches out of its surface (into it below zero), adding or cutting
        /// to match (<see cref="ChiselModelComponent.OperationOutOfSurface"/>) unless an operation is given</summary>
        public static void SetHeight(ChiselExtrudedShapeComponent extruded, float height, CSGOperationType? operation = null)
        {
            if (extruded == null)
                return;
            var model = extruded.GetComponentInParent<ChiselModelComponent>();
            extruded.Operation = operation ?? (model ? model.OperationOutOfSurface(height) :
                                 height > 0 ? CSGOperationType.Additive : CSGOperationType.Subtractive);
            extruded.definition.path.segments[1].position = ChiselPathPoint.DefaultDirection * height;
            extruded.OnValidate();
            // as the placement tools do while dragging, so it is built again
            extruded.ClearHashes();
        }
    }
}
