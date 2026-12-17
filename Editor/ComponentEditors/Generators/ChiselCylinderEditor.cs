using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselCylinderComponent))]
    public sealed class ChiselCylinderEditor : ChiselGeneratorDefinitionEditor<ChiselCylinderComponent, ChiselCylinderDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselCylinderComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselCylinderComponent.kNodeTypeName); }

        static readonly GUIContent kSmoothingContent = new("Smoothing", "How its sides meet; its top and bottom stay flat");

        protected override void OnAfterSettingsGUI()
        {
            SmoothingField(kSmoothingContent, cylinder => cylinder.Smoothing, (cylinder, value) => cylinder.Smoothing = value);
        }

        protected override void OnInspector()
        {
            base.OnInspector();
            KeepLargerDiametersWhenTurnedRound();
        }

        // Elliptical turned off in the inspector keeps the larger diameters, as ChiselCylinder.IsElliptical does
        internal void KeepLargerDiametersWhenTurnedRound()
        {
            TurnOffThroughProperty(nameof(ChiselCylinder.isElliptical), cylinder => cylinder.IsElliptical,
                                   cylinder => cylinder.IsElliptical = false);
        }

        internal override bool HasHandle(string setting) => setting is
            nameof(ChiselCylinder.topDiameterX) or nameof(ChiselCylinder.bottomDiameterX) or
            nameof(ChiselCylinder.height) or nameof(ChiselCylinder.bottomOffset);

        protected override void OnSceneSettingsGUI()
        {
            base.OnSceneSettingsGUI();
            KeepLargerDiametersWhenTurnedRound();
        }
    }
}
