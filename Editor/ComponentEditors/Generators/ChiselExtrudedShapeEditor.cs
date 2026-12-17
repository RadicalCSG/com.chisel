using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselExtrudedShapeComponent))]
    public sealed class ChiselExtrudedShapeEditor : ChiselGeneratorDefinitionEditor<ChiselExtrudedShapeComponent, ChiselExtrudedShapeDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselExtrudedShapeComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselExtrudedShapeComponent.kNodeTypeName); }

        const string kPath = nameof(ChiselExtrudedShapeDefinition.path) + ".";

        static readonly GUIContent kPathClosed = new("Closed Loop", "Whether the path goes round back to where it starts");
        static readonly GUIContent kPathCurveSegments = new("Path Curve Segments", "How many steps each curved segment of the path is cut into; with Smooth Curves, and for a straight segment that rolls the shape, the most it is cut into");

        // what there is to cut into pieces: the curves of its shape, and the parts of its path that curve or roll it
        internal override bool IsUsed(ChiselExtrudedShapeComponent extruded, string setting)
        {
            var path = extruded.definition.path;
            if (setting == nameof(ChiselExtrudedShape.curveSegments))
                return extruded.definition.shape is { HasCurves: true };
            // two points have no way round
            if (setting == kPath + nameof(ChiselPath.closed))
                return path is { segments: { Length: > 2 } };
            PathTurns(path, out var curves, out var curvesRoll, out var linesRoll);
            return setting switch
            {
                nameof(ChiselExtrudedShape.facetedCurves)     => curves || linesRoll,
                // only a side that is twisted is cut into pieces
                nameof(ChiselExtrudedShape.twistedSidePieces) => (curvesRoll || linesRoll) && !extruded.definition.settings.facetedCurves,
                kPath + nameof(ChiselPath.curveSegments)      => curves || linesRoll,
                kPath + nameof(ChiselPath.smoothCurves)       => curves,
                kPath + nameof(ChiselPath.stepDegrees)        => linesRoll || (curves && path.smoothCurves),
                _ => true
            };
        }

        // Whether the path has curves, curves that roll the shape, and straight segments that do
        static void PathTurns(ChiselPath path, out bool curves, out bool curvesRoll, out bool linesRoll)
        {
            curves     = false;
            curvesRoll = false;
            linesRoll  = false;
            if (path == null || path.segments == null || path.segments.Length < 2)
                return;
            using var blob = ChiselPathBlob.Convert(path, Unity.Collections.Allocator.Temp);
            for (int s = 0; s < blob.Value.SegmentCount; s++)
            {
                blob.Value.KindOf(s, out var curved, out var rolled);
                curves     |= curved;
                curvesRoll |= curved && rolled;
                linesRoll  |= !curved && rolled;
            }
        }

        protected override void OnSceneSettingsGUI()
        {
            ChiselIconRows.Group(() =>
            {
                ScenePathField(nameof(ChiselPath.closed), kPathClosed);
                ScenePathField(nameof(ChiselPath.curveSegments), kPathCurveSegments);
                ScenePathField(nameof(ChiselPath.smoothCurves));
                ScenePathField(nameof(ChiselPath.stepDegrees));
                SceneSettingsLeft();
            });
        }

        void ScenePathField(string name, GUIContent label = null)
        {
            if (ShowsInScene(kPath + name))
                DefinitionField(kPath + name, label);
        }
    }
}
