using System.Collections.Generic;
using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>Keeps the generators that use a shared shape or path up to date with it</summary>
#if UNITY_6000_7_OR_NEWER
    // the generators in it are enabled, and leave it when they are disabled, whether or not play mode is entered
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselSharedData
    {
        // the enabled generators that can use a shared shape or path
        static readonly HashSet<ChiselGeneratorComponent> s_Generators = new();

        internal static void Register(ChiselGeneratorComponent generator)
        {
            if (generator is IChiselUsesShape or IChiselUsesPath)
                s_Generators.Add(generator);
        }

        internal static void Unregister(ChiselGeneratorComponent generator) { s_Generators.Remove(generator); }

        public static bool Uses(ChiselGeneratorComponent generator, Object shared)
        {
            if (!shared)
                return false;
            return (generator is IChiselUsesShape shaped && shaped.SharedShape == shared) ||
                   (generator is IChiselUsesPath  pathed && pathed.SharedPath  == shared);
        }

        /// <summary>Adds the enabled generators in the open scenes that use a shared shape or path to users</summary>
        public static void GetUsers(Object shared, List<ChiselGeneratorComponent> users)
        {
            foreach (var generator in s_Generators)
            {
                if (generator && Uses(generator, shared))
                    users.Add(generator);
            }
        }

        /// <summary>Builds every generator using a shared shape or path again, with it as it is now</summary>
        internal static void NotifyChanged(Object shared)
        {
            List<ChiselGeneratorComponent> users = null;
            foreach (var generator in s_Generators)
            {
                if (generator && Uses(generator, shared))
                    (users ??= new()).Add(generator);
            }
            if (users == null)
                return;
            foreach (var generator in users)
                generator.OnValidate();
        }

        /// <summary>Records a shared shape or path for undo before it is changed, with every generator using it: a side
        /// taken out takes its surface with it, on each of them. False, with nothing recorded, when the shared object or
        /// generator (the one it is changed through, if any) is locked. Other generators that are locked change with it,
        /// but aren't recorded</summary>
        public static bool TryRecord(Object shared, ChiselGeneratorComponent generator, string undoName)
        {
            if (!ChiselEditability.TryRecord(generator ? new[] { shared, generator } : new[] { shared }, undoName))
                return false;
            foreach (var user in s_Generators)
            {
                if (user && user != generator && Uses(user, shared) && !ChiselEditability.IsLocked(user))
                    ChiselEditability.TryRecord(user, undoName);
            }
            return true;
        }

        /// <summary>Whether the handles of a generator using a shared shape or path can't change it</summary>
        public static bool IsLockedForUsers(Object shared)
        {
            return shared is IChiselSharedData data && shared &&
                   (data.EditableFrom == ChiselEditableFrom.OnlyHere || ChiselEditability.IsLocked(shared));
        }

        // The shape and path a generator takes from the shared ones it uses, its own copies: it closes them, for instance
        internal static void Take(ChiselGeneratorComponent generator)
        {
            if (generator is IChiselUsesShape shaped && shaped.SharedShape is IChiselSharedShape sharedShape && shaped.SharedShape && sharedShape.Shape != null)
                shaped.ShapeStorage = new Curve2D(sharedShape.Shape);
            if (generator is IChiselUsesPath pathed && pathed.SharedPath is IChiselSharedPath sharedPath && pathed.SharedPath && sharedPath.Path?.segments != null)
                pathed.PathStorage = new ChiselPath(sharedPath.Path);
        }

        /// <summary>Sets a generator's shape, changed, and the shared one it uses with it. Whether it goes round is the
        /// shared shape's own: a generator that always closes it doesn't close it for the others</summary>
        public static void SetShape(IChiselUsesShape generator, Curve2D shape)
        {
            generator.ShapeStorage = shape;
            if (shape != null && generator.SharedShape is IChiselSharedShape shared && generator.SharedShape)
                shared.Shape = new Curve2D(shape) { closed = shared.Shape?.closed ?? shape.closed };
        }

        /// <summary>Sets a generator's path, changed, and the shared one it uses with it</summary>
        public static void SetPath(IChiselUsesPath generator, ChiselPath path)
        {
            generator.PathStorage = path;
            if (path != null && generator.SharedPath is IChiselSharedPath shared && generator.SharedPath)
                shared.Path = new ChiselPath(path);
        }
    }
}
