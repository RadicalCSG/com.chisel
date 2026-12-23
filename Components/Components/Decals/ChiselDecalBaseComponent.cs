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
    public abstract class ChiselDecalBaseComponent : MonoBehaviour, IChiselMessageProvider
    {
        public const string kNoMaterialMessage = "A decal without a material draws nothing";
        public const string kNoSizeMessage     = "The decal has no size, so it covers nothing";

        /// <summary>Why the decal draws nothing, shown in its inspector and in the hierarchy</summary>
        public virtual void GetMessages(IChiselMessageHandler messages)
        {
            if (material == null)
                messages.Warning(kNoMaterialMessage);
            if (HasNoSize)
                messages.Warning(kNoSizeMessage);
        }

        /// <summary>It draws nothing as it is set, so its outline is always drawn, in the problem outline color</summary>
        public virtual bool DrawsNothing => material == null || HasNoSize;

        /// <summary>Its box is too small to draw: as the CSG decides it (DecalVolume), each of its sides must be larger
        /// than <see cref="DecalVolume.kMinSize"/></summary>
        public virtual bool HasNoSize
        {
            get
            {
                var size = settings.size;
                return !IsASize(size.x) || !IsASize(size.y) || !IsASize(size.z);
            }
        }

        /// <summary>Larger than the CSG's smallest decal side either way, and not infinite or NaN</summary>
        protected static bool IsASize(float side) => float.IsFinite(side) && Mathf.Abs(side) > DecalVolume.kMinSize;

        [SerializeField] Material material;
        [SerializeField] ChiselDecalSettings settings = ChiselDecalSettings.Default;

        /// <summary>The settings as they are stored, without what <see cref="Settings"/> takes from the material</summary>
        internal ref readonly ChiselDecalSettings StoredSettings => ref settings;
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
            set { if (material == value) return; material = value; ChiselDecalManager.SetDirty(this); }
        }

        public virtual ChiselDecalSettings Settings
        {
            get => settings;
            set { if (settings.Equals(value)) return; settings = value; ChiselDecalManager.SetDirty(this); }
        }

        /// <summary>The surfaces the decal is limited to (none: every surface it reaches)</summary>
        public IReadOnlyList<ChiselDecalSurfaceTarget> Targets => targets;

        public void SetTargets(IEnumerable<ChiselDecalSurfaceTarget> newTargets)
        {
            targets.Clear();
            if (newTargets != null)
                targets.AddRange(newTargets);
            // saved with the side they are on now
            FollowSides();
            OnTargetsSet();
            ChiselDecalManager.SetDirty(this);
        }

        /// <summary>Finds the surfaces again that are sides of a 2D shape whose points changed. Whether any has another
        /// number now</summary>
        internal bool FollowSides()
        {
            var changed = false;
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                changed   |= target.FollowSide();
                targets[i] = target;
            }
            return changed;
        }

        /// <summary>Whether a surface it is limited to is found by its side</summary>
        internal bool HasSides => targets.Exists(target => target.brush is IChiselShapeSides);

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

        /// <summary>Whether the decal takes the place of the surfaces it covers, instead of being drawn over them</summary>
        public bool ReplacesSurface => !Settings.transparent;

        /// <summary>Whether a transparent decal is drawn on the part of its surfaces it covers itself, cut out along its
        /// outline, instead of a little above them (<see cref="SurfaceOffset"/>).</summary>
        public bool CutsSurface
        {
            get => settings.cutsSurface;
            set { var s = settings; s.cutsSurface = value; Settings = s; }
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
        protected virtual void OnValidate()         { ChiselDecalManager.SetDirty(this); }
        void OnTransformParentChanged()             { ChiselDecalManager.SetDirty(); }
    }
}
