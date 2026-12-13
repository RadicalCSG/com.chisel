using System.Collections.Generic;
using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>
    /// What every decal has: the material it draws with, its settings, and the surfaces it is limited to. A
    /// <see cref="ChiselDecalComponent"/> projects an image through a box or lays it on an edge; a
    /// <see cref="ChiselPolygonDecalComponent"/> is a region of a surface with a material of its own.
    /// </summary>
    /// <remarks>
    /// The decal belongs to the model it is a child of. A decal outside any model draws on every model in its scene.
    /// </remarks>
    // one decal of any kind to a game object
    [DisallowMultipleComponent]
    public abstract class ChiselDecalBaseComponent : MonoBehaviour
    {
        [SerializeField] Material material;
        [SerializeField] ChiselDecalSettings settings = ChiselDecalSettings.Default;
        // Empty: every surface the decal reaches. Otherwise only these, and nothing when none of them exists.
        [SerializeField] List<ChiselDecalSurfaceTarget> targets = new();

        public const string kMaterialName = nameof(material);
        public const string kSettingsName = nameof(settings);
        public const string kTargetsName  = nameof(targets);

        // the list itself, for the derived decals that change it in place
        protected List<ChiselDecalSurfaceTarget> TargetList => targets;

        public Material Material
        {
            get => material;
            set { if (material == value) return; material = value; ChiselDecalManager.SetDirty(); }
        }

        public ChiselDecalSettings Settings
        {
            get => settings;
            set { if (settings.Equals(value)) return; settings = value; ChiselDecalManager.SetDirty(); }
        }

        /// <summary>The surfaces the decal is limited to (none: every surface it reaches)</summary>
        public IReadOnlyList<ChiselDecalSurfaceTarget> Targets => targets;

        public void SetTargets(IEnumerable<ChiselDecalSurfaceTarget> newTargets)
        {
            targets.Clear();
            if (newTargets != null)
                targets.AddRange(newTargets);
            OnTargetsSet();
            ChiselDecalManager.SetDirty();
        }

        /// <summary>The targets were replaced: what was found from the old ones is forgotten</summary>
        protected virtual void OnTargetsSet() { }

        /// <summary>The box's size: the image's width and height, and how deep the decal reaches.</summary>
        public Vector3 Size
        {
            get => settings.size;
            set { var s = settings; s.size = value; Settings = s; }
        }

        /// <summary>The box's center, in the decal's own space.</summary>
        public Vector3 Center
        {
            get => settings.center;
            set { var s = settings; s.center = value; Settings = s; }
        }

        /// <summary>Whether the surfaces below stay (transparent) or are replaced where the decal covers them.</summary>
        public bool Transparent
        {
            get => settings.transparent;
            set { var s = settings; s.transparent = value; Settings = s; }
        }

        public float MaxAngle
        {
            get => settings.maxAngle;
            set { var s = settings; s.maxAngle = value; Settings = s; }
        }

        public float SurfaceOffset
        {
            get => settings.surfaceOffset;
            set { var s = settings; s.surfaceOffset = value; Settings = s; }
        }

        public Vector2 UVScale
        {
            get => settings.uvScale;
            set { var s = settings; s.uvScale = value; Settings = s; }
        }

        public Vector2 UVOffset
        {
            get => settings.uvOffset;
            set { var s = settings; s.uvOffset = value; Settings = s; }
        }

        protected virtual void Reset()
        {
            settings = DefaultSettings;
        }

        /// <summary>The settings a new decal of this kind starts with</summary>
        protected virtual ChiselDecalSettings DefaultSettings => ChiselDecalSettings.Default;

        protected virtual void OnEnable()           { ChiselDecalManager.Register(this); }
        protected virtual void OnDisable()          { ChiselDecalManager.Unregister(this); }
        protected virtual void OnValidate()         { ChiselDecalManager.SetDirty(); }
        void OnTransformParentChanged()             { ChiselDecalManager.SetDirty(); }
    }
}
