using UnityEngine;

namespace Chisel.Core
{
    /// Default group names for ChiselPlacementTools such as <see cref="Chisel.Core.ChiselBoundsPlacementTool"/> 
    /// and <see cref="Chisel.Core.ChiselShapePlacementTool"/>
    public static class ChiselToolGroups
    {
        public const string kBasePrimitives = "Basic Primitives";
        public const string kFreeForm       = "FreeForm";
        public const string kStairs         = "Stairs";

        // When a generator doesn't have a group (no attribute set), it'll use this name
        public const string kDefault        = "Default";
    }


    /// A placement tool that is placed by dragging a box like shape, and fitting the generator inside it
    /// Use <see cref="Chisel.Core.ChiselPlacementToolAttribute"/> to give it a name and group
    public abstract class ChiselBoundsPlacementTool<PlacementToolType> : ScriptableObject
        where PlacementToolType : IChiselNodeGenerator, new()
    {
        public virtual bool CreateAsBrush { get; set; } = false;
        /// <summary>Thinner than this along any axis, the generator isn't built: it is hidden while drawn so thin, and
        /// finishing then makes nothing</summary>
        public virtual float MinimumSize => ChiselGeneratorLimits.kMinSize;
        /// <summary>The generator runs along its depth (z): drawn wider than deep, it is turned to run along the long side</summary>
        public virtual bool AlongLongSide => false;
        /// <summary>The generator runs from the front of its depth (z) to its back: it is turned to start where its depth is
        /// drawn to, and run back to where its base is started</summary>
        public virtual bool TheWayDrawn => false;
        /// <summary>The generator is built around its origin along y, not upwards from it: it is lifted by half its height</summary>
        public virtual bool CenteredOnY => false;
        /// <summary>The generator only goes up from its origin: drawn down, its origin is at the bottom of what is drawn</summary>
        public virtual bool UpwardsOnly => false;
        /// <summary>With Shift held while its height is drawn, its height is this part of its base's longest side: where
        /// it is round (a box is a cube at 1, a hemisphere round at 0.5)</summary>
        public virtual float HeightOfLongestSide => 1.0f;
        public abstract PlacementFlags PlacementFlags { get; }

        /// <summary>The tool's options: of these settings only those marked [PlacementOption] are used, shown and saved.
        /// They start as a reset generator's</summary>
        public PlacementToolType options = ChiselPlacementOptions.Defaults<PlacementToolType>();

        /// <summary>What a generator gets from the tool besides its options and the box, e.g. settings that depend on how
        /// the tool places it</summary>
        public virtual void OnCreate(ref PlacementToolType definition) { }
        public abstract void OnUpdate(ref PlacementToolType definition, Bounds bounds);
        /// <summary>Draws what is being placed as it is drawn while it's edited, with the sizes that are drawn: definition
        /// is the generator as it is made of the box (Place), null before anything is drawn. The handles only show: nothing
        /// drawn with them can be dragged or typed in</summary>
        public abstract void OnPaint(IChiselHandles handles, Bounds bounds, PlacementToolType definition);

        /// <summary>The generator as it is made of this box with these options: reset, given the options and then OnCreate,
        /// then the box (OnUpdate). Not validated: drawn flat (IsFlat) it isn't made, and is shown as drawn</summary>
        public void Place(ref PlacementToolType definition, Bounds bounds)
        {
            definition.Reset();
            ChiselPlacementOptions.Copy(options, ref definition);
            OnCreate(ref definition);
            OnUpdate(ref definition, bounds);
        }

        /// <summary>The generator as it is shown while this box is drawn (OnPaint): made of it (Place), and validated unless
        /// the box is flat (IsFlat)</summary>
        public void PlacePreview(ref PlacementToolType definition, Bounds bounds)
        {
            Place(ref definition, bounds);
            if (!IsFlat(bounds))
                definition.Validate();
        }

        /// <summary>Thinner than MinimumSize along an axis, what is drawn can't be built</summary>
        public bool IsFlat(Bounds bounds)
        {
            var size = bounds.size;
            return Mathf.Abs(size.x) < MinimumSize || Mathf.Abs(size.y) < MinimumSize || Mathf.Abs(size.z) < MinimumSize;
        }

        /// <summary>While its base is drawn, thinner than it can be built: its base's outline with segments sides, as a
        /// cylinder's (its own outline would lie flat as rings and spokes). True when it was drawn.</summary>
        protected bool PaintRoundBase(IChiselHandles handles, Bounds bounds, int segments, string diameterName = "Diameter")
        {
            if (Mathf.Abs(bounds.size[(int)Axis.Y]) >= MinimumSize)
                return false;
            handles.RenderCylinder(bounds, segments);
            handles.DoRoundMeasurements(ref bounds, diameterName: diameterName);
            return true;
        }
    }


    /// A placement tool that is placed by drawing a 2D shape and extruding it
    /// Use <see cref="Chisel.Core.ChiselPlacementToolAttribute"/> to give it a name and group
    public abstract class ChiselShapePlacementTool<PlacementToolType> : ScriptableObject
        where PlacementToolType : IChiselNodeGenerator, new()
    {
        public virtual bool CreateAsBrush { get; set; } = false;
        public virtual void OnCreate(ref PlacementToolType definition, Curve2D shape) { }
        public abstract void OnUpdate(ref PlacementToolType definition, float height);
        public abstract void OnPaint(IChiselHandles handles, Curve2D shape, float height);
    }
}
