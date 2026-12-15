using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using Unity.Mathematics;

using UnityEngine;

namespace Chisel.Core
{
	[Serializable, Flags]
	public enum SurfaceOutputFlags : byte
	{
		None = 0,

		/// <summary>The surface is drawn from behind too: a back face, turned over, that is drawn but doesn't collide</summary>
		DoubleSided		  = (int)((uint)1 << 1),

		/// <summary>The surface gets no lightmap texels: it is never lit by a lightmap, as an unlit surface isn't</summary>
		NoLightmap		  = (int)((uint)1 << 3),
		/// <summary>
		/// The surface gets one lightmap texel: its own lighting doesn't show, as on a surface that gives off light, but a bake
		/// takes the light it gives off from its texels
		/// </summary>
		SingleLightmapTexel = (int)((uint)1 << 5),

		Default = None
	};

	[AddMetadataMenu("Chisel/Surface Parameters"), DisplayName("Chisel Surface Parameters")]
	[DisallowMultipleCustomAssetMetadata, RestrictMetadataAssetTypes(typeof(UnityEngine.Material))]
	public class ChiselSurfaceMetadata : CustomAssetMetadata
	{
		public const string kDestinationFlagsFieldName = nameof(destinationFlags);
		public const string kOutputFlagsName           = nameof(outputFlags);
		public const string kPhysicsMaterialFieldName  = nameof(physicsMaterial);
		public const string kHotspotLayoutFieldName    = nameof(hotspotLayout);
		public const string kHotspotVariantsFieldName  = nameof(hotspotVariants);
		public const string kHotspotSheetsFieldName    = nameof(hotspotSheets);

		public SurfaceDestinationFlags destinationFlags = SurfaceDestinationFlags.Default;
		public SurfaceOutputFlags	   outputFlags		= SurfaceOutputFlags.Default;
		public PhysicsMaterial         physicsMaterial;
		// Surfaces with this material take their uvs from a tile of this layout
		public ChiselHotspotLayout     hotspotLayout;
		// Other materials drawn on the same layout (another texture of the same tiles): a surface is given this material
		// or one of them, as a variation (ChiselHotspotStore)
		public System.Collections.Generic.List<Material> hotspotVariants = new();
		// Other sheets drawn with it (materials whose metadata has a layout of its own, a trim sheet say): matching picks from
		// their tiles too, and a surface given one of theirs is given that material (ChiselHotspotStore)
		public System.Collections.Generic.List<Material> hotspotSheets = new();
		// Whether the material is placed as a decal, and what its new decals start from; not used when building meshes
		public ChiselDecalDefaults decalDefaults = ChiselDecalDefaults.Default;
		public const string kDecalDefaultsFieldName = nameof(decalDefaults);
		// Its decals take the place of the surface they cover, instead of being drawn over it; not used by polygon decals,
		// which have a surface's material
		public bool replaceSurface;
		public const string kReplaceSurfaceFieldName = nameof(replaceSurface);

		/// <summary>Whether a decal of this material replaces the surface it covers: only a decal material's do</summary>
		public bool DecalsReplaceSurface => decalDefaults.isDecal && replaceSurface;

		// The scale the uvs of surfaces with this material get before their own uv matrix, instead of the one from the
		// texture's aspect (ChiselTextureScale); it reaches the meshes through ChiselTextureScale, not this hash
		public bool    overrideUVScale;
		public Vector2 uvScale = Vector2.one;
		public const string kOverrideUVScaleFieldName = nameof(overrideUVScale);
		public const string kUVScaleFieldName         = nameof(uvScale);
		// The layer the colliders of surfaces with this material go on; SurfaceDestinationParameters.kNoColliderLayer for
		// the model's layer
		public int colliderLayer = SurfaceDestinationParameters.kNoColliderLayer;
		public const string kColliderLayerFieldName = nameof(colliderLayer);


		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override int GetHashCode()
		{
			unchecked
			{
				uint physicsMaterialHashcode = (physicsMaterial != null) ? (uint)physicsMaterial.GetHashCode() : 0u;
				uint hotspotLayoutHashcode   = (hotspotLayout != null) ? (uint)hotspotLayout.GetHashCode() : 0u;
				var hash = math.hash(new uint4((uint)destinationFlags, (uint)outputFlags, physicsMaterialHashcode, hotspotLayoutHashcode));
				hash = math.hash(new uint2(hash, (uint)colliderLayer));
				if (hotspotVariants != null)
				{
					foreach (var variant in hotspotVariants)
						hash = math.hash(new uint2(hash, variant != null ? (uint)variant.GetHashCode() : 0u));
				}
				if (hotspotSheets != null)
				{
					foreach (var sheet in hotspotSheets)
						hash = math.hash(new uint3(hash, sheet != null ? (uint)sheet.GetHashCode() : 0u, 1u));
				}
				return (int)hash;
			}
		}

		public override void OnReset()
		{
			physicsMaterial = ChiselProjectSettings.DefaultPhysicsMaterial;
		}
	}
}
