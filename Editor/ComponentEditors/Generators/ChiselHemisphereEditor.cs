using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselHemisphereComponent))]
    public sealed class ChiselHemisphereEditor : ChiselGeneratorDefinitionEditor<ChiselHemisphereComponent, ChiselHemisphereDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselHemisphereComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselHemisphereComponent.kNodeTypeName); }

        static readonly GUIContent kSmoothingContent = new("Smoothing", "How its rounded faces meet; its base stays flat");

        protected override void OnAfterSettingsGUI()
        {
            SmoothingField(kSmoothingContent, hemisphere => hemisphere.Smoothing, (hemisphere, value) => hemisphere.Smoothing = value);
        }

        internal override bool HasHandle(string setting) => setting is
            nameof(ChiselHemisphere.diameterXYZ);
    }
}