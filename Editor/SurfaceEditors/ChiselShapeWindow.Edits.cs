using System;
using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // Edits of what is selected in the 2D Shape window: flipped, snapped to the grid, made into an outline, and copied, cut,
    // pasted and duplicated, as Unity's Edit menu does with objects, through the system clipboard
    public sealed partial class ChiselShapeWindow
    {
        /// <summary>The selected points, or every point when none are</summary>
        List<int> SelectedOrAll()
        {
            var selected = SelectedIndices();
            if (selected.Count > 0)
                return selected;
            for (int p = 0; p < Shape.controlPoints.Length; p++)
                selected.Add(p);
            return selected;
        }

        /// <summary>Whether any point is selected</summary>
        internal bool HasSelectedPoints => edited && Shape != null && selection.selectedPoints != null && System.Array.IndexOf(selection.selectedPoints, true) >= 0;

        internal void SelectPoints(IEnumerable<int> points)
        {
            var selected = new bool[Shape.controlPoints.Length];
            foreach (var p in points)
                selected[p] = true;
            selection.selectedPoints = selected;
            Repaint();
        }

        /// <summary>Mirrors the selected points, or every one, round what the tools turn them round, their tangents with
        /// them</summary>
        internal bool Flip(bool horizontally)
        {
            var points = SelectedOrAll();
            var pivot  = (Vector3)PivotFor(Shape, points);
            var mirror = Matrix4x4.Translate(pivot) * Matrix4x4.Scale(horizontally ? new Vector3(-1, 1, 1) : new Vector3(1, -1, 1)) * Matrix4x4.Translate(-pivot);
            return ChangeOnCanvas(horizontally ? "Flip 2D Points Horizontally" : "Flip 2D Points Vertically", shape => Transformed(shape, points, mirror));
        }

        /// <summary>Puts the selected points, or every one, on the grid, whether points snap to it or not</summary>
        internal bool SnapSelectedToGrid()
        {
            var points = SelectedOrAll();
            return ChangeOnCanvas("Snap 2D Points to Grid", before =>
            {
                var after = new Curve2D(before);
                foreach (var p in points)
                {
                    after.controlPoints[p].position = OnGrid(after.controlPoints[p].position);
                }
                return after;
            });
        }

        /// <summary>Adds an outline through the selected points, see Curve2D.OutlineThrough, a hole where the shape is filled,
        /// and selects it. False when they make none</summary>
        internal bool ShapeFromSelection()
        {
            var shape  = Shape;
            var places = SelectedIndices().ConvertAll(p => shape.controlPoints[p].position);
            var corners = Curve2D.OutlineThrough(places);
            if (corners == null)
            {
                ShowNotification(new GUIContent("An outline needs three points that aren't in one line"));
                return false;
            }
            var points = Array.ConvertAll(corners, place => new CurveControlPoint2D(place));
            if (!ChangeOnCanvas("Add 2D Outline from Selection", before => before.WithOutline(points, before.OperationFor(points))))
                return false;
            SelectOutline(Shape.OutlineCount - 1);
            return true;
        }

        /// <summary>The outlines any of whose points are selected</summary>
        internal List<int> OutlinesWithSelection()
        {
            var shape    = Shape;
            var outlines = new List<int>();
            foreach (var p in SelectedIndices())
            {
                var outline = shape.OutlineOf(p);
                if (outlines.Count == 0 || outlines[^1] != outline)
                    outlines.Add(outline);
            }
            return outlines;
        }

        /// <summary>Mirrors the outlines with selected points across a line through the shape's origin, or no longer does,
        /// whatever they are across the other line</summary>
        internal bool SetSymmetry(ShapeSymmetry across, bool symmetric)
        {
            var outlines = OutlinesWithSelection();
            return outlines.Count > 0 && ChangeOnCanvas("Set 2D Outline Symmetry", before =>
            {
                var after = before;
                foreach (var outline in outlines)
                    after = after.WithSymmetry(outline, symmetric ? after.GetSymmetry(outline) | across : after.GetSymmetry(outline) & ~across);
                return after;
            });
        }

        /// <summary>Mirrors the outlines with selected points across a line, or no longer does when all of them are. Not
        /// for an open shape, which is a line</summary>
        internal bool ToggleSymmetry(ShapeSymmetry across)
        {
            var shape = Shape;
            return shape.closed && SetSymmetry(across, !OutlinesWithSelection().TrueForAll(o => (shape.GetSymmetry(o) & across) != 0));
        }

        /// <summary>Makes the mirror images of the outlines with selected points outlines that can be edited, and selects
        /// them with those they were of. False when there are none</summary>
        internal bool ApplySymmetry()
        {
            var applied = OutlinesWithSelection();
            var before  = Shape;
            if (!ChangeOnCanvas("Apply 2D Outline Symmetry", shape => shape.WithSymmetryApplied(applied)))
                return false;
            var selected = new List<int>();
            for (int o = 0, now = 0; o < before.OutlineCount; o++)
            {
                var copies = applied.Contains(o) ? ShapeSymmetries.CopyCount(before.GetSymmetry(o)) : 1;
                for (int copy = 0; copy < copies; copy++, now++)
                {
                    if (applied.Contains(o))
                        selected.Add(now);
                }
            }
            SelectOutlines(selected);
            return true;
        }

        // what is put on the clipboard: outlines, recognized by the field only it has
        [Serializable]
        sealed class ClipboardOutlines
        {
            public int chiselShapeOutlines = 1;
            public ClipboardOutline[] outlines;
        }

        [Serializable]
        sealed class ClipboardOutline
        {
            public CurveControlPoint2D[] points;
            public ShapeOperation operation;
            public ShapeSymmetry  symmetry;
        }

        // the outlines selected whole
        ClipboardOutline[] SelectedOutlinesCopy()
        {
            var shape    = Shape;
            var outlines = SelectedOutlines();
            var copies   = new ClipboardOutline[outlines.Count];
            for (int o = 0; o < copies.Length; o++)
            {
                var start  = shape.OutlineStart(outlines[o]);
                var points = new CurveControlPoint2D[shape.OutlineEnd(outlines[o]) - start];
                Array.Copy(shape.controlPoints, start, points, 0, points.Length);
                copies[o] = new ClipboardOutline { points = points, operation = shape.GetOperation(outlines[o]), symmetry = shape.GetSymmetry(outlines[o]) };
            }
            return copies;
        }

        // the outlines on the clipboard, null when it has none
        static ClipboardOutline[] OutlinesOnClipboard()
        {
            var text = EditorGUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(text) || !text.Contains(nameof(ClipboardOutlines.chiselShapeOutlines)))
                return null;
            ClipboardOutlines copied;
            try { copied = JsonUtility.FromJson<ClipboardOutlines>(text); }
            catch (ArgumentException) { return null; }
            if (copied?.outlines == null || copied.outlines.Length == 0)
                return null;
            foreach (var outline in copied.outlines)
            {
                if (outline?.points == null || outline.points.Length < 3)
                    return null;
            }
            return copied.outlines;
        }

        /// <summary>Adds outlines after the others, with ids of their own, and selects them. ofShape: they are copies of
        /// outlines of the shape, whose sides have the surfaces of those</summary>
        bool AddOutlines(string name, ClipboardOutline[] outlines, bool ofShape)
        {
            var count = Shape.OutlineCount;
            if (!Change(name, before =>
                {
                    var after = before;
                    foreach (var outline in outlines)
                    {
                        var points = (CurveControlPoint2D[])outline.points.Clone();
                        for (int p = 0; p < points.Length; p++)
                        {
                            points[p] = Curve2D.CopyOf(points[p]);
                            if (!ofShape)
                                points[p].copyOf = 0;
                        }
                        after = after.WithOutline(points, outline.operation, outline.symmetry);
                    }
                    return after;
                }))
                return false;
            var added = new List<int>();
            for (int o = count; o < Shape.OutlineCount; o++)
                added.Add(o);
            SelectOutlines(added);
            return true;
        }

        void CopySelected() => EditorGUIUtility.systemCopyBuffer = JsonUtility.ToJson(new ClipboardOutlines { outlines = SelectedOutlinesCopy() });

        // Copy, Cut, Paste and Duplicate from Unity's Edit menu; false when it isn't one of them
        bool ClipboardCommand(string command, bool execute, bool editable)
        {
            switch (command)
            {
                case ChiselUnityCommands.kCopy:
                    if (SelectedOutlines().Count == 0)
                        return false;
                    if (execute) CopySelected();
                    return true;
                case ChiselUnityCommands.kCut:
                    if (SelectedOutlines().Count == 0 || !editable)
                        return false;
                    if (execute)
                    {
                        CopySelected();
                        RemoveSelected();
                    }
                    return true;
                case ChiselUnityCommands.kPaste:
                {
                    var outlines = editable ? OutlinesOnClipboard() : null;
                    if (outlines == null)
                        return false;
                    if (execute) AddOutlines("Paste 2D Outlines", outlines, ofShape: false);
                    return true;
                }
                case ChiselUnityCommands.kDuplicate:
                    if (SelectedOutlines().Count == 0 || !editable)
                        return false;
                    if (execute) AddOutlines("Duplicate 2D Outlines", SelectedOutlinesCopy(), ofShape: true);
                    return true;
            }
            return false;
        }
    }
}
