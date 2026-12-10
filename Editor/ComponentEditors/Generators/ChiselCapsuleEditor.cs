using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselCapsuleComponent))]
    public sealed class ChiselCapsuleEditor : ChiselGeneratorDefinitionEditor<ChiselCapsuleComponent, ChiselCapsuleDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselCapsuleComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselCapsuleComponent.kNodeTypeName); }

        static readonly GUIContent kSmoothingContent = new("Smoothing", "How its round faces meet: of its rounded top and bottom, and its sides; a flat top or bottom stays flat");

        protected override void OnAfterSettingsGUI()
        {
            SmoothingField(kSmoothingContent, capsule => capsule.Smoothing, (capsule, value) => capsule.Smoothing = value);
        }

        protected override void OnInspector()
        {
            base.OnInspector();
            KeepLargerDiameterWhenTurnedRound();
        }

        // Elliptical turned off in the inspector keeps the larger diameter, as ChiselCapsule.IsElliptical does
        internal void KeepLargerDiameterWhenTurnedRound()
        {
            TurnOffThroughProperty(nameof(ChiselCapsule.isElliptical), capsule => capsule.IsElliptical,
                                   capsule => capsule.IsElliptical = false);
        }
    }
}
