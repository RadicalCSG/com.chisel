using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselSphereComponent))]
    public sealed class ChiselSphereEditor : ChiselGeneratorDefinitionEditor<ChiselSphereComponent, ChiselSphereDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselSphereComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselSphereComponent.kNodeTypeName); }

        static readonly GUIContent kSmoothingContent = new("Smoothing", "How its faces meet");

        protected override void OnAfterSettingsGUI()
        {
            SmoothingField(kSmoothingContent, sphere => sphere.Smoothing, (sphere, value) => sphere.Smoothing = value);
        }

        internal override bool HasHandle(string setting) => setting is
            nameof(ChiselSphere.diameterXYZ) or nameof(ChiselSphere.offsetY);
    }
}