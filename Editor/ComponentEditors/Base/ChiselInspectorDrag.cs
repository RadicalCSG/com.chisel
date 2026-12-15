using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // Applies what is changed in the inspector of generators. While a value is dragged, each step applies what was dragged to
    // the generators as they were when the drag began: what validating corrected in an earlier step isn't kept, so dragged
    // back, a generator is as it was
    sealed class ChiselInspectorDrag
    {
        bool                        dragging;
        int                         control;
        // each generator as it was when the drag began, never updated
        SerializedObject[]          starts;
        // the values the drag changed so far, and those this step changed
        readonly HashSet<string>    changed     = new();
        readonly List<string>       changedNow  = new();

        // before the inspector is drawn, as the control that takes the event marks it as used
        public void BeginEvent()
        {
            var type = Event.current.rawType;
            dragging = type == EventType.MouseDown || type == EventType.MouseDrag;
            // the same control can be dragged again
            if (type == EventType.MouseDown || GUIUtility.hotControl != control)
                End();
        }

        public void End()
        {
            if (starts != null)
            {
                foreach (var start in starts)
                    start.Dispose();
            }
            starts  = null;
            control = 0;
            changed.Clear();
        }

        public void Apply(SerializedObject serializedObject, string definitionName)
        {
            if (!dragging || GUIUtility.hotControl == 0 || !serializedObject.hasModifiedProperties)
            {
                ChiselEditability.TryApply(serializedObject);
                return;
            }

            // all of them, or none
            var targets = serializedObject.targetObjects;
            if (!ChiselEditability.TryMakeEditable(targets))
            {
                serializedObject.Update();
                return;
            }

            if (starts == null)
            {
                control = GUIUtility.hotControl;
                starts  = System.Array.ConvertAll(targets, target => new SerializedObject(target));
            }

            changedNow.Clear();
            using (var current = new SerializedObject(targets))
                FindChanges(serializedObject, current, changedNow);
            changed.UnionWith(changedNow);

            for (int i = 0; i < targets.Length; i++)
            {
                using var current = new SerializedObject(targets[i]);
                using var edited  = new SerializedObject(targets[i]);
                edited.CopyFromSerializedProperty(starts[i].FindProperty(definitionName));
                // a value changed earlier in the drag, but not by this step, stays as that left it
                foreach (var path in changed)
                    Copy(current, edited, path);
                foreach (var path in changedNow)
                    Copy(serializedObject, edited, path);
                ChiselEditability.TryApply(edited);
            }
            serializedObject.Update();
        }

        static void Copy(SerializedObject from, SerializedObject to, string path)
        {
            var property = from.FindProperty(path);
            if (property != null)
                to.CopyFromSerializedProperty(property);
        }

        // The paths of the values that differ, as deep as they go: one part of a vector changed, the others can still differ
        // between the generators
        static void FindChanges(SerializedObject edited, SerializedObject current, List<string> paths)
        {
            var property = edited.GetIterator();
            var enter    = true;
            while (property.Next(enter))
            {
                enter = false;
                var before = current.FindProperty(property.propertyPath);
                if (before != null && SerializedProperty.DataEquals(property, before))
                    continue;
                if (before != null && HasParts(property) && !(property.isArray && property.arraySize != before.arraySize))
                    enter = true;
                else
                    paths.Add(property.propertyPath);
            }
        }

        static bool HasParts(SerializedProperty property) => property.propertyType is
            SerializedPropertyType.Generic or SerializedPropertyType.Vector2 or SerializedPropertyType.Vector3 or SerializedPropertyType.Vector4;
    }
}
