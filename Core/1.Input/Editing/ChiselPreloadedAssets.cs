#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Chisel.Core
{
    /// <summary>
    /// The assets a player loads at its start (Player Settings' preloaded assets), where Chisel puts the project's settings
    /// assets a player needs. Player Settings are changed only when their file may be (<see cref="ChiselEditability"/>).
    /// </summary>
    public static class ChiselPreloadedAssets
    {
        public const string kPlayerSettingsFile = "ProjectSettings/ProjectSettings.asset";

        public static bool Contains(Object asset)
        {
            if (!asset)
                return false;
            foreach (var preloaded in PlayerSettings.GetPreloadedAssets())
            {
                if (preloaded == asset)
                    return true;
            }
            return false;
        }

        /// <summary>Preloads asset in place of every other asset of its type; false when it isn't preloaded because
        /// Player Settings are locked or checking them out failed</summary>
        public static bool TryAdd(Object asset)
        {
            if (!asset)
                return false;
            if (Contains(asset))
                return true;
            if (!ChiselEditability.TryMakeFilesEditable(kPlayerSettingsFile))
                return false;
            var type = asset.GetType();
            var preloaded = new List<Object>(PlayerSettings.GetPreloadedAssets());
            preloaded.RemoveAll(other => other == null || other.GetType() == type);
            preloaded.Add(asset);
            PlayerSettings.SetPreloadedAssets(preloaded.ToArray());
            return true;
        }
    }
}
#endif
