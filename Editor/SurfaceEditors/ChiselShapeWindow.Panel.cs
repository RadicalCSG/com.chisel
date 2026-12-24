using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // What the mouse is over, the selected points' values, which are shown over the canvas, and the background image's settings
    public sealed partial class ChiselShapeWindow
    {
        // as the Scene view's context menu has them
        static readonly (ControlPointConstraint type, string name, string hint)[] kPointTypes = ChiselPointTypeMenu.kShapeTypes;

        const string kOnTheNextText = "Points are in the same place as the point after them. The side between the two has no length, and they can't be rounded";
        static readonly GUIContent kSelectOnTheNextContent = new("Select Them");
        const string kSelectOnTheNextName = "Select Points in One Place";
        const string kSelectOnTheNextText = "select the first point of each two in the same place, to move them apart or remove them";

        static readonly GUIContent kImageContent        = new("Background Image", "An image to trace, behind the grid with its middle on the shape's origin. Only shown in this window, not part of the shape");
        static readonly GUIContent kImageWidthContent   = new("Width",   "How wide the image is; its height follows");
        static readonly GUIContent kImageOpacityContent = new("Opacity", "How much of the image is seen");

        // below the hierarchy's rows, only while there are such points: which they are is marked on the canvas
        void PointsOnTheNextWarning(Curve2D shape)
        {
            if (PointsOnTheNext(shape).Count == 0)
                return;
            EditorGUILayout.HelpBox(kOnTheNextText, MessageType.Warning);
            if (GUILayout.Button(Keyed(kSelectOnTheNextContent, ChiselShapeWindowShortcuts.kSelectPointsInOnePlaceId, kSelectOnTheNextName, kSelectOnTheNextText), EditorStyles.miniButton))
            {
                SelectPointsOnTheNext();
                GUIUtility.ExitGUI();
            }
        }

        // The outlines and points under the mouse, highlighted on the canvas and in the hierarchy: of a row there (a
        // group's are all of its outlines), or what a press on the canvas would pick (a side is its two points). Gathered
        // again on each move of the mouse, while what is under it is drawn
        readonly List<int> hoveredOutlines = new(), outlinesUnderMouse = new();
        readonly List<int> hoveredPoints   = new(), pointsUnderMouse   = new();
        bool    gathersHover;
        bool    hoversRow, rowUnderMouse;
        Vector2 windowOrigin;

        /// <summary>The outlines the mouse is over, in the hierarchy or on the canvas</summary>
        internal IReadOnlyList<int> HoveredOutlines => hoveredOutlines;
        /// <summary>The points the mouse is over, in the hierarchy or on the canvas: two for a side</summary>
        internal IReadOnlyList<int> HoveredPoints => hoveredPoints;
        internal bool IsOutlineHovered(int outline) => hoveredOutlines.Contains(outline);
        internal bool IsPointHovered(int point)     => hoveredPoints.Contains(point);

        void BeginHover(Event evt)
        {
            gathersHover = evt.type == EventType.MouseMove;
            if (gathersHover)
            {
                outlinesUnderMouse.Clear();
                pointsUnderMouse.Clear();
                rowUnderMouse = false;
            }
            else if (evt.type == EventType.MouseLeaveWindow && hoveredOutlines.Count + hoveredPoints.Count > 0)
            {
                hoveredOutlines.Clear();
                hoveredPoints.Clear();
                Repaint();
            }
        }

        /// <summary>An outline is under the mouse; only heard while the mouse moves</summary>
        internal void HoverOutline(int outline) => Hover(outlinesUnderMouse, outline);

        /// <summary>The row of a point in the hierarchy is under the mouse; only heard while the mouse moves</summary>
        internal void HoverPointRow(int point)
        {
            Hover(pointsUnderMouse, point);
            rowUnderMouse = true;
        }

        void Hover(List<int> underMouse, int which)
        {
            if (gathersHover && which >= 0 && !underMouse.Contains(which))
                underMouse.Add(which);
        }

        // what a press here would pick: a point, a side, or the outline whose surface it is
        void HoverOnCanvas(Vector2 local)
        {
            if (HandleUtility.nearestControl == selectId)
            {
                HoverOutline(Shape.OutlineAt(ToShape(local)));
                return;
            }
            Hover(pointsUnderMouse, SceneHandles.Curve2DHandleLogic.PointUnderMouse(handleId));
            var side = SceneHandles.Curve2DHandleLogic.SideUnderMouse(handleId);
            if (side < 0 || side >= Shape.controlPoints.Length)
                return;
            Hover(pointsUnderMouse, side);
            Hover(pointsUnderMouse, Shape.NextPoint(side));
        }

        void EndHover()
        {
            if (!gathersHover)
                return;
            gathersHover = false;
            if (hoversRow == rowUnderMouse && AreSame(hoveredOutlines, outlinesUnderMouse) && AreSame(hoveredPoints, pointsUnderMouse))
                return;
            hoversRow = rowUnderMouse;
            hoveredOutlines.Clear();
            hoveredOutlines.AddRange(outlinesUnderMouse);
            hoveredPoints.Clear();
            hoveredPoints.AddRange(pointsUnderMouse);
            Repaint();
        }

        // each has none twice
        static bool AreSame(List<int> a, List<int> b)
        {
            if (a.Count != b.Count)
                return false;
            foreach (var item in a)
            {
                if (!b.Contains(item))
                    return false;
            }
            return true;
        }

        const float kImageAreaPadding = 4;
        const float kImageLabelWidth  = 56;

        // the image's settings, and its width and opacity once there is one
        float ImageAreaHeight()
        {
            var lines = image ? 4 : 2;
            return lines * EditorGUIUtility.singleLineHeight + (lines - 1) * EditorGUIUtility.standardVerticalSpacing + kImageAreaPadding * 2;
        }

        // below the hierarchy, apart from it by a line; also without a shape, as it is the window's and not the shape's
        void ImageArea(Rect area)
        {
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(area.x, area.y, area.width, kSplitterWidth), ChiselEditorColors.Separator);
            GUILayout.BeginArea(new Rect(area.x + kImageAreaPadding, area.y + kSplitterWidth + kImageAreaPadding, area.width - kImageAreaPadding * 2, area.height - kSplitterWidth - kImageAreaPadding * 2));
            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = kImageLabelWidth;
            ImageSettings();
            EditorGUIUtility.labelWidth = labelWidth;
            GUILayout.EndArea();
        }

        // what the window shows, not what it edits: also for a locked shape
        void ImageSettings()
        {
            EditorGUILayout.LabelField(kImageContent, EditorStyles.boldLabel);
            image = (Texture2D)EditorGUILayout.ObjectField(image, typeof(Texture2D), false);
            if (!image)
                return;
            imageWidth   = Mathf.Max(kMinImageWidth, ChiselValueFieldGUI.Layout(kImageWidthContent, imageWidth, ChiselValueKind.Distance));
            imageOpacity = EditorGUILayout.Slider(kImageOpacityContent, imageOpacity, 0, 1);
        }

        readonly List<int> pointsOnTheNext = new();

        // the points in the same place as the one after them, until it is asked again
        internal List<int> PointsOnTheNext(Curve2D shape)
        {
            pointsOnTheNext.Clear();
            shape.GetPointsOnTheNext(pointsOnTheNext);
            return pointsOnTheNext;
        }

        // which of the selected points a field is of, and the numbers of its row: reused, so drawing allocates little
        readonly List<int> fieldPoints = new();
        readonly float[]   rowNumbers  = new float[2];
        readonly bool[]    rowMixed    = new bool[2], rowChanged = new bool[2];

        /// <summary>The selected points' values, as the inspector shows several objects: one the points differ in is mixed,
        /// and set for them all once it is changed. Left out is what none of them uses</summary>
        internal void SelectedPointsGUI(float width)
        {
            var shape = edited ? Shape : null;
            if (shape == null)
                return;
            var labelWidth = EditorGUIUtility.labelWidth;
            var mixedValue = EditorGUI.showMixedValue;
            var wideMode   = EditorGUIUtility.wideMode;
            // on one line each, however narrow
            EditorGUIUtility.wideMode   = true;
            EditorGUIUtility.labelWidth = CurveControlPoint2DPropertyDrawer.LabelsWidth() + 4;
            try
            {
                using (new EditorGUI.DisabledScope(!CanChangeOnCanvas))
                {
                    VectorRow(width, CurveControlPoint2DPropertyDrawer.kPositionContent, "Move 2D Points", shape, _ => true, point => point.position,
                              (after, p, value) => after.controlPoints[p].position = value);
                    for (int side = 0; side < 2; side++)
                    {
                        var which = side;
                        VectorRow(width, side == 0 ? CurveControlPoint2DPropertyDrawer.kTangent1Content : CurveControlPoint2DPropertyDrawer.kTangent2Content,
                                  "Set 2D Point Tangent", shape, point => CurveControlPoint2D.HasTangent(point.GetConstraint(which)), point => point.GetTangent(which),
                                  (after, p, value) => after.controlPoints[p].SetTangent(which, value));
                    }
                    for (int side = 0; side < 2; side++)
                    {
                        if (FindPoints(shape, _ => true))
                            TypeRow(width, side, shape);
                    }
                    if (CurveControlPoint2DPropertyDrawer.ShowsSmoothSide(edited) && FindPoints(shape, _ => true))
                        SmoothSideRow(width, shape);
                    if (FindPoints(shape, point => point.IsRounded))
                        RadiusRow(width, shape);
                }
            }
            finally
            {
                EditorGUI.showMixedValue    = mixedValue;
                EditorGUIUtility.labelWidth = labelWidth;
                EditorGUIUtility.wideMode   = wideMode;
            }
        }

        /// <summary>How many rows <see cref="SelectedPointsGUI"/> draws</summary>
        internal int SelectedPointsRows()
        {
            var shape = edited ? Shape : null;
            if (shape == null || !FindPoints(shape, _ => true))
                return 0;
            // the position and two types
            var rows = 3;
            if (CurveControlPoint2DPropertyDrawer.ShowsSmoothSide(edited))                                         rows++;
            if (FindPoints(shape, point => CurveControlPoint2D.HasTangent(point.constraint1)))                     rows++;
            if (FindPoints(shape, point => CurveControlPoint2D.HasTangent(point.constraint2)))                     rows++;
            if (FindPoints(shape, point => point.IsRounded))                                                       rows++;
            return rows;
        }

        // the selected points that use a value; false when none do
        bool FindPoints(Curve2D shape, System.Predicate<CurveControlPoint2D> uses)
        {
            fieldPoints.Clear();
            var selected = selection.selectedPoints;
            for (int p = 0; selected != null && p < selected.Length && p < shape.controlPoints.Length; p++)
            {
                if (selected[p] && uses(shape.controlPoints[p]))
                    fieldPoints.Add(p);
            }
            return fieldPoints.Count > 0;
        }

        static Rect Row(float width) => EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight, GUILayout.Width(width));

        void VectorRow(float width, GUIContent label, string undoName, Curve2D shape, System.Predicate<CurveControlPoint2D> uses, System.Func<CurveControlPoint2D, Vector2> get, System.Action<Curve2D, int, Vector2> set)
        {
            if (!FindPoints(shape, uses))
                return;
            var first = get(shape.controlPoints[fieldPoints[0]]);
            for (int i = 0; i < 2; i++)
            {
                rowNumbers[i] = ChiselValueFieldGUI.ToShown(ChiselValueKind.Distance, first[i]);
                rowMixed[i]   = false;
                foreach (var p in fieldPoints)
                    rowMixed[i] |= get(shape.controlPoints[p])[i] != first[i];
            }
            if (!ChiselVectorFields.Numbers(Row(width), label, null, rowNumbers, ChiselValueKind.Distance, rowMixed, rowChanged))
                return;
            var value = new Vector2(ChiselValueFieldGUI.FromShown(ChiselValueKind.Distance, rowNumbers[0]), ChiselValueFieldGUI.FromShown(ChiselValueKind.Distance, rowNumbers[1]));
            SetNumbers(undoName, uses, get, set, value, rowChanged[0], rowChanged[1]);
        }

        /// <summary>Sets the changed numbers of a value for the selected points that use it; one not changed stays as each
        /// point has it</summary>
        internal void SetNumbers(string undoName, System.Predicate<CurveControlPoint2D> uses, System.Func<CurveControlPoint2D, Vector2> get, System.Action<Curve2D, int, Vector2> set,
                                 Vector2 value, bool changedX, bool changedY)
        {
            if (!FindPoints(Shape, uses))
                return;
            ChangePoints(undoName, (after, p) =>
            {
                var own = get(after.controlPoints[p]);
                set(after, p, new Vector2(changedX ? value.x : own.x, changedY ? value.y : own.y));
            });
        }

        void TypeRow(float width, int side, Curve2D shape)
        {
            var type = shape.controlPoints[fieldPoints[0]].GetConstraint(side);
            EditorGUI.showMixedValue = fieldPoints.Exists(p => shape.controlPoints[p].GetConstraint(side) != type);
            EditorGUI.BeginChangeCheck();
            var chosen = (ControlPointConstraint)EditorGUI.EnumPopup(Row(width), side == 0 ? CurveControlPoint2DPropertyDrawer.kType1Content : CurveControlPoint2DPropertyDrawer.kType2Content, type);
            if (EditorGUI.EndChangeCheck())
                ChangePoints("Set 2D Point Type", (after, p) => SceneHandles.Curve2DHandleUtility.SetPointConstraintOfSide(after, p, side, chosen));
        }

        void SmoothSideRow(float width, Curve2D shape)
        {
            var smooth = shape.controlPoints[fieldPoints[0]].smoothSide;
            EditorGUI.showMixedValue = fieldPoints.Exists(p => shape.controlPoints[p].smoothSide != smooth);
            EditorGUI.BeginChangeCheck();
            smooth = EditorGUI.Toggle(Row(width), CurveControlPoint2DPropertyDrawer.kSmoothSideContent, smooth);
            if (EditorGUI.EndChangeCheck())
                ChangePoints("Set 2D Smooth Side", (after, p) => after.controlPoints[p].smoothSide = smooth);
        }

        void RadiusRow(float width, Curve2D shape)
        {
            var radius = shape.controlPoints[fieldPoints[0]].radius;
            EditorGUI.showMixedValue = fieldPoints.Exists(p => shape.controlPoints[p].radius != radius);
            if (ChiselValueFieldGUI.Field(Row(width), CurveControlPoint2DPropertyDrawer.kRadiusContent, radius, ChiselValueKind.Distance) is { } changed)
                ChangePoints("Set 2D Point Radius", (after, p) => after.controlPoints[p].radius = Mathf.Max(0, changed));
        }

        // changes the points a field is of, of a new shape, so undo keeps the one it was
        void ChangePoints(string name, System.Action<Curve2D, int> change)
        {
            ChangeOnCanvas(name, before =>
            {
                var after = new Curve2D(before);
                foreach (var p in fieldPoints)
                    change(after, p);
                return after;
            });
        }

        // changes every selected point of a new shape, so undo keeps the one it was
        bool ChangeSelected(string name, System.Action<Curve2D, int> change)
        {
            var selected = SelectedIndices();
            return ChangeOnCanvas(name, before =>
            {
                var after = new Curve2D(before);
                foreach (var p in selected)
                    change(after, p);
                return after;
            });
        }

        internal bool SetType(ControlPointConstraint type) =>
            ChangeSelected("Set 2D Point Type", (after, p) => SceneHandles.Curve2DHandleUtility.SetPointConstraint(after, p, type));

        internal bool SetOperation(int outline, ShapeOperation operation) =>
            Change("Set 2D Outline Operation", before => before.WithOperation(outline, operation));

        /// <summary>Sets what the selected groups do, and the outlines with selected points that aren't in one of them; all
        /// but the first outline, which is always additive</summary>
        internal bool SetOperationOfSelected(ShapeOperation operation)
        {
            var shape    = Shape;
            var outlines = OutlinesWithSelection();
            var groups   = new List<int>(selectedGroups);
            if (groups.Count > 0)
            {
                var hierarchy = ShapeHierarchy.Of(shape);
                var inGroups  = new List<int>();
                foreach (var group in groups)
                {
                    if (hierarchy.Find(-group) is { } node)
                        ShapeHierarchy.GetOutlines(node, inGroups);
                }
                outlines.RemoveAll(inGroups.Contains);
            }
            outlines.Remove(0);
            if (outlines.Count == 0 && groups.Count == 0)
                return false;
            return Change("Set 2D Outline Operation", before =>
            {
                var after = before;
                foreach (var outline in outlines)
                    after = after.WithOperation(outline, operation);
                if (groups.Count == 0)
                    return after;
                var set = after.ValidGroups.Clone() as ShapeGroup[];
                for (int g = 0; g < set.Length; g++)
                {
                    if (groups.Contains(set[g].id))
                        set[g].operation = operation;
                }
                return after.WithOutlinesInOrder(Identity(after.OutlineCount), set);
            });
        }

        static int[] Identity(int count)
        {
            var order = new int[count];
            for (int i = 0; i < count; i++)
                order[i] = i;
            return order;
        }

        /// <summary>Selects the first point of each two in the same place</summary>
        internal void SelectPointsOnTheNext() => SelectPoints(PointsOnTheNext(Shape));

        // A button's content, with its shortcut's key, read now as the user may have changed it, in its tooltip
        internal static GUIContent Keyed(GUIContent content, string id, string what) => Keyed(content, id, content.text, what);

        internal static GUIContent Keyed(GUIContent content, string id, string name, string what)
        {
            content.tooltip = ChiselShapeWindowShortcuts.Tooltip(id, name, what);
            return content;
        }
    }
}
