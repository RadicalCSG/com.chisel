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
        public virtual void OnCreate(ref PlacementToolType definition) { }
        public abstract void OnUpdate(ref PlacementToolType definition, Bounds bounds);
        /// <summary>Draws what is being placed as it is drawn while it's edited, with the sizes that are drawn. The handles
        /// only show: nothing drawn with them can be dragged or typed in</summary>
        public abstract void OnPaint(IChiselHandles handles, Bounds bounds);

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
