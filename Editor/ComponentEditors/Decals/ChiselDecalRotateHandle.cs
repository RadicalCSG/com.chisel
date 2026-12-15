using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// The rotate handle of a selected box or polygon decal: a knob on a ring round it, on the side that is up in it,
    /// dragged to turn the decal on its surface. It turns about its middle and keeps facing its surface. The angle shown
    /// and snapped is that of its up from the world's up (on a floor or ceiling, from the world's forward),
    /// counter-clockwise as seen looking at the surface.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselDecalRotateHandle
    {
        const string kUndoName = "Rotate Decal";
        // in handle sizes: never so small that it gets in the way of the move gizmo's arrows
        const float  kMinimumRadius = 1.0f;
        // and this much further out than the decal, clear of the dot that sizes its side
        const float  kGap = 0.25f;
        // how nearly the world's up is out of a surface that is a floor or a ceiling
        const float  kNearlyUp = 0.99f;
        static readonly int kRotateHash = "ChiselDecalRotate".GetHashCode();

        internal struct Ring
        {
            // where it turns, the axis it turns about (into its surface), where the angle is 0, and its own up
            public Vector3 center, axis, zero, up;
            // round the decal
            public float   radius;

            public readonly float Angle => AngleRingHandle.AngleOf(center, axis, zero, center + up);
        }

        // the decal being turned as it was when it was taken hold of: turned from there each time, so nothing adds up
        static ChiselDecalBaseComponent s_Decal;
        static Ring                     s_StartRing;
        static Vector3                  s_StartPosition;
        static Quaternion               s_StartRotation;
        static readonly List<Vector2>   s_StartShape = new();

        static readonly List<Vector2> s_Shape = new();

        /// <summary>Whether the handle is shown: not beside Unity's own rotate handle, unless the decal is being edited</summary>
        internal static bool Shown(Tool tool, bool editing) => editing || (tool != Tool.Rotate && tool != Tool.View);

        /// <summary>The ring round a decal; false for one that can't be turned on its surface (a trim lies along its edge)</summary>
        internal static bool TryGetRing(ChiselDecalBaseComponent decal, out Ring ring)
        {
            var transform = decal.transform;
            var toWorld   = transform.localToWorldMatrix;
            ring = new Ring { up = transform.up };
            switch (decal)
            {
                case ChiselPolygonDecalComponent polygon:
                {
                    ChiselDecalSlide.ShapeOf(polygon, s_Shape);
                    if (s_Shape.Count == 0)
                        return false;
                    var middle = Vector2.zero;
                    foreach (var corner in s_Shape)
                        middle += corner;
                    // a polygon decal faces into its surface
                    ring.axis   = transform.forward;
                    ring.center = toWorld.MultiplyPoint3x4(middle / s_Shape.Count);
                    foreach (var corner in s_Shape)
                        ring.radius = Mathf.Max(ring.radius, Vector3.Distance(ring.center, toWorld.MultiplyPoint3x4(corner)));
                    break;
                }
                case ChiselDecalComponent { Shape: ChiselDecalShape.Box }:
                {
                    var settings = decal.Settings;
                    if (settings.projection != ChiselDecalProjection.Omni)
                        toWorld *= (Matrix4x4)ChiselDecalSettings.SkewMatrix(settings.skew);
                    ring.axis   = -transform.forward;
                    ring.center = toWorld.MultiplyPoint3x4(new Vector3(settings.center.x, settings.center.y, 0));
                    ring.radius = Mathf.Max(toWorld.MultiplyVector(new Vector3(settings.size.x, 0, 0)).magnitude,
                                            toWorld.MultiplyVector(new Vector3(0, settings.size.y, 0)).magnitude) * 0.5f;
                    break;
                }
                default:
                    return false;
            }
            ring.zero = Vector3.ProjectOnPlane(Mathf.Abs(ring.axis.y) > kNearlyUp ? Vector3.forward : Vector3.up, ring.axis).normalized;
            return true;
        }

        /// <summary>Takes hold of a decal, which <see cref="To"/> then turns; false when it can't be turned</summary>
        internal static bool Begin(ChiselDecalBaseComponent decal)
        {
            s_Decal = null;
            if (decal == null || ChiselEditability.IsLocked(decal) || !TryGetRing(decal, out s_StartRing))
                return false;
            s_StartShape.Clear();
            if (decal is ChiselPolygonDecalComponent polygon)
                ChiselDecalSlide.ShapeOf(polygon, s_StartShape);
            s_StartPosition = decal.transform.position;
            s_StartRotation = decal.transform.rotation;
            s_Decal = decal;
            return true;
        }

        /// <summary>Turns the held decal so its up is at an angle of its ring</summary>
        internal static void To(float angle)
        {
            if (s_Decal == null || !ChiselLockGUI.TryRecord(new Object[] { s_Decal, s_Decal.transform }, kUndoName))
                return;
            var turn = Quaternion.AngleAxis(angle - s_StartRing.Angle, s_StartRing.axis);
            s_Decal.transform.SetPositionAndRotation(s_StartRing.center + turn * (s_StartPosition - s_StartRing.center), turn * s_StartRotation);
            // its corners on the surface's edges let go of them, and those that come to lie on one stay there
            if (s_Decal is ChiselPolygonDecalComponent polygon)
                polygon.SetPolygon(s_StartShape);
            Undo.FlushUndoRecordObjects();
            EditorUtility.SetDirty(s_Decal);
            ChiselDecalManager.SetDirty();
        }

        internal static void End() => s_Decal = null;

        internal static void Handle(ChiselDecalBaseComponent decal, bool editing)
        {
            var id  = GUIUtility.GetControlID(kRotateHash, FocusType.Passive);
            var hot = GUIUtility.hotControl == id;
            if (!hot && s_Decal == decal)
                End();
            if (!hot && (!Shown(Tools.current, editing) || !ChiselDecalSlide.ShowsControlPoints(Event.current)))
                return;
            if (!TryGetRing(decal, out var ring))
                return;
            var size    = HandleUtility.GetHandleSize(ring.center);
            var radius  = Mathf.Max(ring.radius + size * kGap, size * kMinimumRadius);
            var outline = new RingOutline(radius, 0);
            var from    = outline.Position(ring.Angle, 0);
            var active  = hot || (GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id);
            using (new Handles.DrawingScope(active ? SceneHandles.PreSelectionColor : ChiselColors.DecalHandles.Value, Matrix4x4.identity))
            {
                var to = AngleRingHandle.DoHandle(id, from, ring.center, ring.axis, ring.zero, outline);
                if (to != from && (s_Decal == decal || Begin(decal)))
                    To(RingOutline.Angle(to));
            }
        }
    }
}
