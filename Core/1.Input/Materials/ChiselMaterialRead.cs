using System;
using UnityEngine;

namespace Chisel.Core
{
    /// <summary>
    /// A material's properties are read inside this (using), so that reading them doesn't mark it as changed: Unity 7 marks
    /// a material with a URP shader the first time one of its properties is read, and what is marked is written to disk with
    /// the next save of the project. A material that was already changed stays so.
    /// </summary>
    public readonly struct ChiselMaterialRead : IDisposable
    {
#if UNITY_EDITOR
        // null when it was already changed
        readonly Material unchanged;
#endif

        public ChiselMaterialRead(Material material)
        {
#if UNITY_EDITOR
            unchanged = (material != null && !UnityEditor.EditorUtility.IsDirty(material)) ? material : null;
#endif
        }

        public void Dispose()
        {
#if UNITY_EDITOR
            if (unchanged != null && UnityEditor.EditorUtility.IsDirty(unchanged))
                UnityEditor.EditorUtility.ClearDirty(unchanged);
#endif
        }
    }
}
