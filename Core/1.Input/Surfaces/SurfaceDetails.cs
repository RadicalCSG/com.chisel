using System;
using System.Runtime.InteropServices;
using Unity.Mathematics;

namespace Chisel.Core
{
    // Separate struct so that we can create a property drawer for it
    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct SmoothingGroup
    {
        public UInt32 value;

        public static implicit operator uint(SmoothingGroup smoothingGroup) { return smoothingGroup.value; }
        public static implicit operator SmoothingGroup(uint smoothingGroup) { return new SmoothingGroup() { value = smoothingGroup }; }
	}


	/// <summary>Flags that define how surfaces in a <see cref="Chisel.Core.BrushMesh"/> behave.</summary>
	/// <seealso cref="Chisel.Core.BrushMesh.Polygon"/>
	/// <seealso cref="Chisel.Core.BrushMesh"/>	
	[Serializable, Flags]
    public enum SurfaceDetailFlags : byte
    {
        /// <summary>The surface has no flags set</summary>
        None = 0,

        /// <summary>When set, the surface texture coordinates are calculated in world-space instead of brush-space</summary>
        TextureIsInWorldSpace	= (int)((uint)1 << 1),

		VertexPainted			= (int)((uint)1 << 2), // subdivide surfaces to be able to vertex paint it

		// Set on the surfaces a displaced surface's columns are made with, not by hand: the columns of one surface are
		// smoothed together, whatever their smoothing groups
		SmoothedAsColumns		= (int)((uint)1 << 3),

		Default = None
    }

	// How hotspot mapping treats a surface whose material has a hotspot layout
	[Serializable, StructLayout(LayoutKind.Sequential)]
	public struct HotspotSurface
	{
		// The id of the tile kept on this surface; 0 lets matching choose
		public int  pinnedTile;
		// The sheet the pinned tile is on: 0, the layout's own; otherwise its place in the material's other sheets
		// (ChiselSurfaceMetadata.hotspotSheets, index + 1)
		public int  pinnedSheet;
		// Tells identical tiles apart for this surface
		public uint seed;
		// Degrees the texture turns around the surface's normal, counter-clockwise seen from in front
		public float rotation;
		// How many times the tile's pixels a unit the surface takes; 0 is 1, the tile's own density
		public float density;
		// The texture mirrored left to right
		public bool  mirror;
		// The texture mirrored top to bottom
		public bool  mirrorY;
		// How far a repeating tile's repeats move along the texture's right and up, in repeats
		public float2 offset;

		public readonly float Density => density > 0 ? density : 1;

		/// <summary>What tile matching is seeded with: the surface's seed hashed with its number, so surfaces with the same
		/// seed are told apart</summary>
		public static uint MatchSeed(uint seed, int descriptionIndex) => math.hash(new uint2(seed, (uint)descriptionIndex));

		/// <summary>The seed that, on the surface numbered to, matches as this one does on the surface numbered from, for a
		/// surface whose number changes. The hash of a uint2 is a * k1 + b * k2 + c, so the change in number is made up in
		/// the seed; k1 and k2 are taken from the hash itself.</summary>
		public static uint SeedMovedTo(uint seed, int from, int to)
		{
			if (from == to)
				return seed;
			unchecked
			{
				var origin = math.hash(new uint2(0, 0));
				var k1     = math.hash(new uint2(1, 0)) - origin;
				var k2     = math.hash(new uint2(0, 1)) - origin;
				if ((k1 & 1) == 0)
					return seed;
				// the inverse of k1 modulo 2^32, by Newton's iteration: each step doubles the bits that are right
				var inverse = k1;
				for (int i = 0; i < 5; i++)
					inverse *= 2 - k1 * inverse;
				return seed + (uint)(from - to) * k2 * inverse;
			}
		}
	}

	/// <summary>
    /// Describes part of a surface that is specific for each surface individually, 
    /// such as how the texture coordinates and normals are calculated, and if a surface is, 
    /// for example, <see cref="Chisel.Core.SurfaceDestinationFlags.Renderable"/> and/or 
	/// <see cref="Chisel.Core.SurfaceDestinationFlags.Collidable" /> etc.
    /// </summary>
	/// <seealso cref="Chisel.Core.SurfaceDestinationFlags"/>
	/// <seealso cref="Chisel.Core.SurfaceDetailFlags"/>
	/// <seealso cref="Chisel.Core.SmoothingGroup"/>
	/// <seealso cref="Chisel.Core.BrushMesh.Polygon"/>
	/// <seealso cref="Chisel.Core.BrushMesh"/>
	[Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct SurfaceDetails
    {
        public const string kSmoothingGroupName = nameof(smoothingGroup);
        public const string kSmoothingGroupTooltip = "Faces of the same brush or shape that share a group are smoothed together. In no group, a face is flat, unless the model's smoothing angle smooths it.";
		public const string kDetailFlagsName    = nameof(detailFlags);
		public const string kUV0Name            = nameof(UV0);

		/// <value>The current normal smoothing group, 0 means that the surface doesn't do any smoothing</value>
		/// <remarks><note>This is only used when normals are set to be generated using the <see cref="Chisel.Core.VertexChannelFlags"/>.</note></remarks>
		[UnityEngine.Tooltip(kSmoothingGroupTooltip)]
		public SmoothingGroup       smoothingGroup;

        /// <value>Surface specific flags</value>
        [UnityEngine.HideInInspector]
        public SurfaceDetailFlags   detailFlags;

		/// <value>2x4 matrix to calculate UV0 coordinates from vertex positions.</value>
		/// <remarks><note>This is only used when uv0 channels are set to be generated using the <see cref="Chisel.Core.VertexChannelFlags"/>.</note></remarks>
		public UVMatrix             UV0;

		public HotspotSurface       hotspot;

        // .. more UVMatrices can be added when more UV channels are supported


        public static readonly SurfaceDetails Default = new()
        {
            smoothingGroup = 0,
            detailFlags    = SurfaceDetailFlags.Default,
            UV0            = UVMatrix.Centered
        };
	}
}