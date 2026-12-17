using Chisel.Core;
using Chisel.Components;
using UnityEditor;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselRevolvedShapeComponent))]
    public sealed class ChiselRevolvedShapeEditor : ChiselGeneratorDefinitionEditor<ChiselRevolvedShapeComponent, ChiselRevolvedShapeDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselRevolvedShapeComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselRevolvedShapeComponent.kNodeTypeName); }

        // a shape of straight sides has no curves to cut into segments
        internal override bool IsUsed(ChiselRevolvedShapeComponent revolved, string setting) =>
            setting != nameof(ChiselRevolvedShape.curveSegments) || revolved.definition.shape is { HasCurves: true };
    }
}