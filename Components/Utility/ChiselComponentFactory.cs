using System;
using System.Collections.Generic;

using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselComponentFactory
	{
		/// <summary>A T added to gameObject, recorded for undo; null when gameObject is locked (ChiselEditability)</summary>
		public static T AddComponent<T>(GameObject gameObject) where T : ChiselNodeComponent
        {
            if (!gameObject)
                return null;

            bool prevActive = gameObject.activeSelf;
            if (prevActive)
                gameObject.SetActive(false);
            try
            {
                return ChiselEditability.TryAddComponent(gameObject, typeof(T)) as T;
            }
            finally
            {
                if (prevActive)
                    gameObject.SetActive(prevActive);
            }
        }

        public static void SetTransform<T>(T component, Transform parent, Matrix4x4 trsMatrix) where T : ChiselNodeComponent
        {
            if (!component)
                return;
            SetTransform(component.transform, parent, trsMatrix);
        }

        public static void SetTransform<T>(T component, Matrix4x4 trsMatrix) where T : ChiselNodeComponent
        {
            if (!component)
                return;
            SetTransform(component.transform, trsMatrix);
        }

        public static void SetTransform(Transform transform, Matrix4x4 trsMatrix)
        {
            if (!transform)
                return;
            SetTransform(transform, (transform == null) ? null : transform.parent, trsMatrix);
        }

        public static void SetTransform(Transform transform, Transform parent, Matrix4x4 trsMatrix)
        {
            if (!transform ||
                !ChiselEditability.TryRecord(transform, "Move child node to given position"))
                return;
            if (parent)
                transform.SetLocal(parent.worldToLocalMatrix * trsMatrix);
            else
                transform.SetLocal(trsMatrix);
        }

		readonly static Dictionary<string, string> s_CleanedupTypenames = new();

        static string NameOf(Type type)
        {
            string orgTypename = type.Name;
            if (!s_CleanedupTypenames.TryGetValue(orgTypename, out var typename))
            {
                typename = orgTypename;
                if (typename.StartsWith("Chisel"))
                    typename = typename.Substring("Chisel".Length);
                if (typename.EndsWith("Component"))
                    typename = typename.Substring(0, typename.Length - "Component".Length);
                s_CleanedupTypenames[orgTypename] = typename;
            }
            return typename;
        }

        public static T Create<T>(string name, Transform parent, Matrix4x4 trsMatrix) where T : ChiselNodeComponent
        {
            if (string.IsNullOrEmpty(name))
            {
#if UNITY_EDITOR
                name = UnityEditor.GameObjectUtility.GetUniqueNameForSibling(parent, NameOf(typeof(T)));
#else
                name = NameOf(typeof(T));
#endif
            }
            return Create(typeof(T), name, parent, trsMatrix, evenIfLocked: false) as T;
        }

        /// <summary>A new GameObject with a component of type under parent (without one, in the active scene); null, with
        /// nothing made, when objects may not be added there (ChiselEditability.TryMakeEditableToAdd)</summary>
        public static Component Create(Type type, string name, Transform parent, Matrix4x4 trsMatrix)
        {
            if (string.IsNullOrEmpty(name))
            {
#if UNITY_EDITOR
                name = UnityEditor.GameObjectUtility.GetUniqueNameForSibling(parent, type.Name);
#else
                name = type.Name;
#endif
            }
            return Create(type, name, parent, trsMatrix, evenIfLocked: false);
        }

        /// <summary>As Create, whether or not the scene is locked: only for what Chisel needs to show what is already in a
        /// scene (ChiselEditability.CreateGameObjectEvenIfLocked)</summary>
        internal static T CreateEvenIfLocked<T>(string name) where T : ChiselNodeComponent
        {
            return Create(typeof(T), name, null, Matrix4x4.identity, evenIfLocked: true) as T;
        }

        static Component Create(Type type, string name, Transform parent, Matrix4x4 trsMatrix, bool evenIfLocked)
        {
            var undoName      = "Created " + name;
            var newGameObject = evenIfLocked ? ChiselEditability.CreateGameObjectEvenIfLocked(name, parent, undoName)
                                             : ChiselEditability.TryCreateGameObject(name, parent, undoName);
            if (!newGameObject)
                return null;
            newGameObject.SetActive(false);
            try
            {
                var brushTransform = newGameObject.transform;
                if (parent)
                    brushTransform.SetLocal(parent.worldToLocalMatrix * trsMatrix);
                else
                    brushTransform.SetLocal(trsMatrix);
                // made just now, so whatever locks the scene already let it be made
                return ChiselEditability.AddComponentEvenIfLocked(newGameObject, type);
            }
            finally
            {
                newGameObject.SetActive(true);
            }
        }
         
        public static T Create<T>(string name, Transform parent, Vector3 position, Quaternion rotation, Vector3 scale) where T : ChiselNodeComponent
        {
            return Create<T>(name, parent, Matrix4x4.TRS(position, rotation, scale));
        }

        public static T Create<T>(string name, ChiselModelComponent model) where T : ChiselNodeComponent { return Create<T>(name, model ? model.transform : null, Vector3.zero, Quaternion.identity, Vector3.one); }
        public static T Create<T>(string name, Transform parent = null) where T : ChiselNodeComponent { return Create<T>(name, parent, Vector3.zero, Quaternion.identity, Vector3.one); }
        public static T Create<T>(Transform parent, Vector3 position, Quaternion rotation, Vector3 scale) where T : ChiselNodeComponent { return Create<T>(null, parent, position, rotation, scale); }
        public static T Create<T>(Transform parent, Matrix4x4 trsMatrix) where T : ChiselNodeComponent { return Create<T>(null, parent, trsMatrix); }
        public static T Create<T>(Transform parent = null) where T : ChiselNodeComponent { return Create<T>(null, parent, Vector3.zero, Quaternion.identity, Vector3.one); }
        public static T Create<T>(Vector3 position, Quaternion rotation, Vector3 scale) where T : ChiselNodeComponent { return Create<T>(null, (Transform)null, position, rotation, scale); }
        public static T Create<T>(Matrix4x4 trsMatrix) where T : ChiselNodeComponent { return Create<T>(null, (Transform)null, trsMatrix); }
        public static T Create<T>(ChiselModelComponent model, Vector3 position, Quaternion rotation, Vector3 scale) where T : ChiselNodeComponent { return Create<T>(null, model ? model.transform : null, position, rotation, scale); }
        public static T Create<T>(ChiselModelComponent model, Matrix4x4 trsMatrix) where T : ChiselNodeComponent { return Create<T>(null, model ? model.transform : null, trsMatrix); }
        public static T Create<T>(ChiselModelComponent model) where T : ChiselNodeComponent { return Create<T>(null, model ? model.transform : null, Vector3.zero, Quaternion.identity, Vector3.one); }
        public static T Create<T>(string name, ChiselModelComponent model, Matrix4x4 trsMatrix) where T : ChiselNodeComponent { return Create<T>(name, model ? model.transform : null, trsMatrix); }
        public static T Create<T>(string name, ChiselModelComponent model, Vector3 position, Quaternion rotation, Vector3 scale) where T : ChiselNodeComponent { return Create<T>(name, model ? model.transform : null, position, rotation, scale); }
    }
}
