using System;
using System.Runtime.InteropServices;
using Unity.Mathematics;

namespace Chisel.Core
{
	/// <summary>Define which layers of <see cref="Chisel.Core.BrushMesh.Polygon"/>s of <seealso cref="Chisel.Core.BrushMesh"/>es that should be combined to create meshes.</summary>
	/// <remarks>
	/// <note>
	/// The CSG process has no concept of, for instance, <see cref="Chisel.Core.SurfaceDestinationFlags.Renderable"/> or <see cref="Chisel.Core.SurfaceDestinationFlags.Collidable"/> 
	/// flags and just compares the bits set on the <see cref="SurfaceDestinationFlags"/> of the <see cref="Chisel.Core.BrushMesh.Polygon"/>s with the bits set in the <see cref="Chisel.Core.MeshQuery"/>.
	/// </note>
	/// <note>
	/// Only bits 0-23 can be used for layers, the 24th bit is used to find <see cref="Chisel.Core.SurfaceDestinationFlags.Discarded"/> polygons.
	/// </note>
	/// </remarks>
	/// <seealso cref="Chisel.Core.BrushMesh"/>
	/// <seealso cref="Chisel.Core.BrushMesh.Polygon"/>
	/// <seealso cref="Chisel.Core.MeshQuery"/>
	[Serializable, Flags] 
    public enum SurfaceDestinationFlags : int // 24 bits max
    {
        /// <summary>No layers, can be used to find <see cref="Chisel.Core.BrushMesh.Polygon"/>s that are not assigned to any layers.</summary>
        /// <remarks>Can be used to find all the polygons that have been set to be 'hidden'.</remarks>
        None						= 0,
        
        /// <summary>Find the polygons that: are visible</summary>
        Renderable					= (int)((uint)1 <<  0),

        /// <summary>Find the polygons that: cast shadows</summary>
        ShadowCasting				= (int)((uint)1 <<  1),

        /// <summary>Find the polygons that: receive shadows</summary>
        ShadowReceiving				= (int)((uint)1 <<  2),

        /// <summary>Find the polygons that: are part of a collider</summary>
        Collidable					= (int)((uint)1 <<  3),

        ExcludedFromGlobalIllumination	= (int)((uint)1 <<  4),

        /// <summary>Find the polygons that: are visible and cast shadows.</summary>
        RenderShadowsCasting		= Renderable | ShadowCasting,

        /// <summary>Find the polygons that: are visible and receive shadows.</summary>
        RenderShadowsReceiving		= Renderable | ShadowReceiving,

        /// <summary>
        /// Find the polygons that: are visible, cast shadows and receive shadows.
        /// </summary>
        RenderShadowReceiveAndCasting	= Renderable | ShadowCasting | ShadowReceiving,

        /// <summary>
        /// Find the polygons that: are visible, cast shadows and receive shadows. and generate colliders
        /// </summary>
        Default         			= RenderShadowReceiveAndCasting | Collidable,


		/// <summary>
		/// Find the polygons that: are visible, double sided, cast shadows and receive shadows. and generate colliders
		/// </summary>
		All							= Renderable | ShadowCasting | ShadowReceiving | Collidable,

        /// <summary>Find polygons that have been removed by the CSG process, this can be used for debugging.</summary>
        Discarded					= (int)((uint)1 << 23)
    };

	public static class SurfaceDestinationFlagsExtensions
	{
		/// <summary>The flags of a surface that is output at all: drawn, casting shadows or colliding</summary>
		public const SurfaceDestinationFlags kOutput = SurfaceDestinationFlags.RenderShadowsCasting | SurfaceDestinationFlags.Collidable;

		public static SurfaceDestinationFlags Normalize(this SurfaceDestinationFlags flags)
		{
			if ((flags & kOutput) == SurfaceDestinationFlags.None)
				return SurfaceDestinationFlags.None;
			if ((flags & SurfaceDestinationFlags.Renderable) != SurfaceDestinationFlags.Renderable)
				flags &= ~SurfaceDestinationFlags.ShadowReceiving;
			if ((flags & SurfaceDestinationFlags.ShadowCasting) != SurfaceDestinationFlags.ShadowCasting)
				flags |= SurfaceDestinationFlags.ExcludedFromGlobalIllumination;
			return flags;
		}

		/// <summary>The flags that decide which of a model's generated renderers draws a surface</summary>
		public const SurfaceDestinationFlags kRendererFlags = SurfaceDestinationFlags.RenderShadowReceiveAndCasting | SurfaceDestinationFlags.ExcludedFromGlobalIllumination;

		/// <summary>
		/// The index of the generated renderer that draws the surfaces a renderable <see cref="Chisel.Core.MeshQuery"/> finds:
		/// its <see cref="SurfaceDestinationFlags.Renderable"/>, <see cref="SurfaceDestinationFlags.ShadowCasting"/> and
		/// <see cref="SurfaceDestinationFlags.ShadowReceiving"/> bits, plus 8 when it is kept out of the baked lighting.
		/// </summary>
		public static int RendererIndex(this SurfaceDestinationFlags query)
		{
			return (int)(query & SurfaceDestinationFlags.RenderShadowReceiveAndCasting) |
				   (((query & SurfaceDestinationFlags.ExcludedFromGlobalIllumination) != SurfaceDestinationFlags.None) ? 8 : 0);
		}
	}

	/// <summary>Index into one of the parameters of <seealso cref="SurfaceDestinationParameters"/></summary>
	/// <remarks>Used to generate a mesh, by querying for a specific surface layer parameter index.
	/// For example, the first layer parameter could be an index to a specific Material to render, 
	/// which could be used by all surface types that are renderable.
	/// <note>The number of parameters is the same as in <see cref="Chisel.Core.SurfaceDestinationParameters"/>.</note>
	/// </remarks>
	/// <seealso cref="Chisel.Core.BrushMesh"/>
	/// <seealso cref="Chisel.Core.BrushMesh.Polygon"/>
	/// <seealso cref="Chisel.Core.SurfaceDestinationParameters"/>
	[Serializable]
    public enum SurfaceParameterIndex : byte
    {
        /// <summary>No parameter index is used</summary>
        None				= 0,

        /// <summary>Find polygons and create a mesh for each unique <see cref="Chisel.Core.SurfaceDestinationParameters.parameter1"/>.</summary>
        /// <seealso cref="Chisel.Core.SurfaceDestinationParameters.parameter1"/>.
        Parameter1 = 1,

        /// <summary>Find polygons and create a mesh for each unique <see cref="Chisel.Core.SurfaceDestinationParameters.parameter2"/>.</summary>
        /// <seealso cref="Chisel.Core.SurfaceDestinationParameters.parameter2"/>.
        Parameter2 = 2,


        // Human readable versions of the above categories


        /// <summary>Find polygons and create a mesh for each unique Material</summary>
        /// <remarks>alias of <see cref="Chisel.Core.SurfaceParameterIndex.Parameter1"/>.</remarks>
        /// <seealso cref="Chisel.Core.SurfaceDestinationParameters.parameter1"/>.
        RenderMaterial = Parameter1,

        /// <summary>Find polygons and create a mesh for each unique PhysicMaterial</summary>
        /// <remarks>alias of <see cref="Chisel.Core.SurfaceParameterIndex.Parameter2"/>.</remarks>
        /// <seealso cref="Chisel.Core.SurfaceDestinationParameters.parameter2"/>.
        PhysicsMaterial = Parameter2,

        
        MaxParameterIndex = Parameter2
    };

	/// <summary>This struct describes what layers a surface is part of, and user set layer indices</summary>
	/// <remarks>Setting layer indices can be used to, for example, assign things like [Material](https://docs.unity3d.com/ScriptReference/Material.html)s and [PhysicMaterial](https://docs.unity3d.com/ScriptReference/PhysicMaterial.html)s to a surface.
	/// Currently only 3 layer indices are supported, more might be added in the future.
	/// <note>The number of parameters is the same as in <see cref="Chisel.Core.SurfaceParameterIndex"/>.</note>
	/// </remarks>
	/// <seealso cref="Chisel.Core.BrushMesh"/>
	/// <seealso cref="Chisel.Core.BrushMesh.Polygon"/>
	/// <seealso cref="Chisel.Core.MeshQuery"/>
	/// <seealso cref="Chisel.Core.SurfaceDestinationFlags"/>
	/// <seealso cref="Chisel.Core.SurfaceParameterIndex"/>
	/// <summary>Holds the 64-bit layer-parameter values (e.g. <see cref="UnityEngine.EntityId"/>s as ulong) for a surface.</summary>
	[Serializable, StructLayout(LayoutKind.Sequential)]
	public struct SurfaceParameterValues
	{
		public ulong value0;
		public ulong value1;
		public ulong this[int index]
		{
			readonly get { return index == 0 ? value0 : value1; }
			set { if (index == 0) value0 = value; else value1 = value; }
		}
	}

	[Serializable, StructLayout(LayoutKind.Sequential)]
	public struct SurfaceDestinationParameters
    {
        public const int ParameterCount = 2;
        public readonly static SurfaceDestinationFlags[] kSurfaceDestinationParameterFlagMask = new[]
        {
            SurfaceDestinationFlags.Renderable,
            SurfaceDestinationFlags.Collidable
        };
        public const int kRenderableLayer = 0;
        public const int kColliderLayer = 1;

        public readonly static SurfaceDestinationParameters Empty = new() { parameters = default };


		/// <value>First layer-parameter.</value>
		/// <remarks>Could be, for instance, an entityID to a [Material](https://docs.unity3d.com/ScriptReference/Material.html), which can then be found using [EditorUtility.InstanceIDToObject](https://docs.unity3d.com/ScriptReference/EditorUtility.InstanceIDToObject.html)
		/// A value of 0 means that it's not set.
		/// <code>
		///	mySurfaceLayer.<paramref name="parameter1"/> = UnityEngine.EntityId.ToULong(myMaterial.GetEntityId());
		///	... generate your mesh ...
		///	Material myMaterial = Resources.EntityIdToObject(UnityEngine.EntityId.FromULong(myGeneratedMeshContents.surfaceParameter)) as Material;
		/// </code>
		/// </remarks>
		/// <seealso cref="Chisel.Core.SurfaceParameterIndex.Parameter1"/>.
		public ulong			parameter1 { get { return parameters[kRenderableLayer]; } set { parameters[kRenderableLayer] = value; } }

		/// <value>Second layer-parameter.</value>
		/// <remarks>Could be, for instance, an entityID to a [PhysicMaterial](https://docs.unity3d.com/ScriptReference/PhysicMaterial.html), which can then be found using [EditorUtility.InstanceIDToObject](https://docs.unity3d.com/ScriptReference/EditorUtility.InstanceIDToObject.html)
		/// A value of 0 means that it's not set.
		/// <code>
		///	mySurfaceLayer.<paramref name="parameter2"/> = UnityEngine.EntityId.ToULong(myPhysicMaterial.GetEntityId());
		///	... generate your mesh ...
		///	PhysicMaterial myMaterial = Resources.EntityIdToObject(UnityEngine.EntityId.FromULong(myGeneratedMeshContents.surfaceParameter)) as PhysicsMaterial;
		/// </code>
		/// </remarks>
		/// <seealso cref="Chisel.Core.SurfaceParameterIndex.Parameter2"/>.
		public ulong			parameter2 { get { return parameters[kColliderLayer]; } set { parameters[kColliderLayer] = value; } }

        // .. this could be extended in the future, when necessary
        public SurfaceParameterValues parameters;

		/// <value>The layer the surface's collider goes on, plus one; 0 puts it on the model's layer. Colliders are split by
		/// it as well as by <see cref="parameter2"/>.</value>
		public byte				colliderLayer;

		public const int kNoColliderLayer = -1;

		/// <summary>The stored value of a collider layer (0..31), or of <see cref="kNoColliderLayer"/></summary>
		public static byte ColliderLayerValue(int layer) => (layer >= 0 && layer < 32) ? (byte)(layer + 1) : (byte)0;
    }
}
