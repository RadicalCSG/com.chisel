using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Chisel.Core;

using UnityEngine;
using UnityEngine.Rendering;

namespace Chisel.Components
{
    // Can't use UnityEditor.UnwrapParam since it's not marked as Serializable
    [Serializable]
    public sealed class SerializableUnwrapParam
    {
        public const string kAngleErrorName       = nameof(angleError);
        public const string kAreaErrorName        = nameof(areaError);
        public const string kHardAngleName        = nameof(hardAngle);
        public const string kPackMarginPixelsName = nameof(packMarginPixels);

        public const float minAngleError = 0.001f;
        public const float maxAngleError = 1.000f;

        public const float minAreaError  = 0.001f;
        public const float maxAreaError  = 1.000f;

        public const float minHardAngle  = 1;
        public const float maxHardAngle  = 179;

        public const float minPackMargin = 1;
        public const float maxPackMargin = 256;

		[Range(minAngleError, maxAngleError)] public float angleError;
		[Range(minAreaError,  maxAreaError )] public float areaError;
		[Range(minHardAngle,  maxHardAngle )] public float hardAngle;
		[Range(minPackMargin, maxPackMargin)] public float packMarginPixels;

#if UNITY_EDITOR
        public static float GetDefaultAngleError()
		{
			UnityEditor.UnwrapParam.SetDefaults(out var defaults);
			return defaults.angleError;
		}

		public static float GetDefaultAreaError()
		{
			UnityEditor.UnwrapParam.SetDefaults(out var defaults);
			return defaults.areaError;
		}

		public static float GetDefaultHardAngle()
		{
			UnityEditor.UnwrapParam.SetDefaults(out var defaults);
			return defaults.hardAngle;
		}

		public static float GetDefaultPackMarginPixels()
		{
			UnityEditor.UnwrapParam.SetDefaults(out var defaults);
			return LightmapUVSettings.kDefaultPaddingTexels;
		}

		public void Reset()
		{
			UnityEditor.UnwrapParam.SetDefaults(out var defaults);
			angleError = defaults.angleError;
			areaError = defaults.areaError;
			hardAngle = defaults.hardAngle;
			packMarginPixels = LightmapUVSettings.kDefaultPaddingTexels;
		}
#endif
	}

	[Serializable]
    public sealed class ChiselGeneratedColliderSettings
    {
        public const string kIsTriggerName      = nameof(isTrigger);
        public const string kConvexName         = nameof(convex);

        public bool                         isTrigger;
        public bool		                    convex;
        
        // If the cookingOptions are not the default values it would force a full slow rebake later, 
        // even if we already did a Bake in a job
        public const string kCookingOptionsName = nameof(cookingOptions);
//      public const string kSkinWidthName      = nameof(skinWidth);
        public MeshColliderCookingOptions   cookingOptions;
//      public float	                    skinWidth;

        public void Reset()
        {
            isTrigger       = false;
            convex          = false;
            cookingOptions	= (MeshColliderCookingOptions)(2|4|8);
            //skinWidth     = 0.01f;
        }
    }

    [Serializable]
    public sealed class ChiselGeneratedRenderSettings
	{
        public const string kMotionVectorGenerationModeName = nameof(motionVectorGenerationMode);
        public const string kAllowOcclusionWhenDynamicName  = nameof(allowOcclusionWhenDynamic);
        public const string kRenderingLayerMaskName         = nameof(renderingLayerMask);
        public const string kReflectionProbeUsageName       = nameof(reflectionProbeUsage);
        public const string kLightProbeUsageName            = nameof(lightProbeUsage);
        public const string kLightProbeVolumeOverrideName   = nameof(lightProbeProxyVolumeOverride);
        public const string kProbeAnchorName                = nameof(probeAnchor);
        public const string kReceiveGIName                  = nameof(receiveGI);
        public const string kSubtractiveWorkflowName        = nameof(subtractiveWorkflow);
        public const string kNormalSmoothingName            = nameof(normalSmoothing);
        public const string kNormalSmoothingAngleName       = nameof(normalSmoothingAngle);
        public const string kCastShadowsName                = nameof(castShadows);
        public const string kReceiveShadowsName             = nameof(receiveShadows);
        
#if UNITY_EDITOR
		public const string kUVGenerationSettingsName           = nameof(uvGenerationSettings);
        public const string kLightmapParametersName             = nameof(lightmapParameters);
        public const string kImportantGIName                    = nameof(importantGI);
        public const string kOptimizeUVsName                    = nameof(optimizeUVs);
        public const string kIgnoreNormalsForChartDetectionName = nameof(ignoreNormalsForChartDetection);
        public const string kScaleInLightmapName                = nameof(scaleInLightmap);
        public const string kAutoUVMaxDistanceName              = nameof(autoUVMaxDistance);
        public const string kAutoUVMaxAngleName                 = nameof(autoUVMaxAngle);
        public const string kMinimumChartSizeName               = nameof(minimumChartSize);
        public const string kStitchLightmapSeamsName            = nameof(stitchLightmapSeams);
#endif

        public GameObject                       lightProbeProxyVolumeOverride;
        public Transform                        probeAnchor;
        public MotionVectorGenerationMode		motionVectorGenerationMode		= MotionVectorGenerationMode.Object;
        public ReflectionProbeUsage				reflectionProbeUsage			= ReflectionProbeUsage.BlendProbes;
        public LightProbeUsage					lightProbeUsage					= LightProbeUsage.BlendProbes;
        public bool                             allowOcclusionWhenDynamic       = true;
        public uint                             renderingLayerMask              = ~(uint)0;
        public ReceiveGI						receiveGI						= ReceiveGI.LightProbes;
        /// <summary>
        /// Whether the model casts shadows at all, as a MeshRenderer's Cast Shadows. A surface also needs its
        /// material's destination flags to cast them.
        /// </summary>
        public bool                             castShadows                     = true;
        /// <summary>Whether the model receives shadows at all, as a MeshRenderer's Receive Shadows (see castShadows)</summary>
        public bool                             receiveShadows                  = true;
        public bool                             subtractiveWorkflow             = false;
        public bool                             normalSmoothing                 = false;
        [Range(0, 180)] public float            normalSmoothingAngle            = 45.0f;
        /// <summary>
        /// The lightmap texels a unit of the model got when its lightmap coordinates were last laid out: the lighting's lightmap
        /// resolution times scaleInLightmap. Kept up to date in the editor, so a build lays them out the same way; 0 for the default.
        /// </summary>
        [HideInInspector] public float          lightmapTexelsPerUnit           = 0.0f;
        /// <summary>The texels between lightmap charts they were laid out with (uvGenerationSettings.packMarginPixels in the editor)</summary>
        [HideInInspector] public float          lightmapPaddingTexels           = 0.0f;
        /// <summary>The largest lightmap a renderer may ask for, in texels, when the model bakes lightmaps; else 0 (no lightmap split)</summary>
        [HideInInspector] public int            lightmapMaxSize                 = 0;

#if UNITY_EDITOR
        // SerializedObject access Only
        [SerializeField] 
        UnityEditor.LightmapParameters      lightmapParameters				= null;
        [SerializeField] 
        bool								importantGI						= false;
        [SerializeField] 
        bool								optimizeUVs                     = false;	// "Preserve UVs"
        [SerializeField] 
        bool								ignoreNormalsForChartDetection  = false;
        [SerializeField] 
        float							    autoUVMaxDistance				= 0.5f;
        [SerializeField] 
        float							    autoUVMaxAngle					= 89;
        [SerializeField]
        int								    minimumChartSize				= 4;

        [NonSerialized]
        internal bool serializedObjectFieldsDirty = true;
        public void SetDirty() { serializedObjectFieldsDirty = true; }
        public UnityEditor.LightmapParameters   LightmapParameters				{ get { return lightmapParameters; } set { lightmapParameters = value; serializedObjectFieldsDirty = true; } }
        public bool								ImportantGI						{ get { return importantGI; } set { importantGI = value; serializedObjectFieldsDirty = true; } }
        public bool								OptimizeUVs                     { get { return optimizeUVs; } set { optimizeUVs = value; serializedObjectFieldsDirty = true; } }
        public bool								IgnoreNormalsForChartDetection  {get { return ignoreNormalsForChartDetection; } set { ignoreNormalsForChartDetection = value; serializedObjectFieldsDirty = true; } }
        public float							AutoUVMaxDistance				{get { return autoUVMaxDistance; } set { autoUVMaxDistance = value; serializedObjectFieldsDirty = true; } }
        public float							AutoUVMaxAngle					{get { return autoUVMaxAngle; } set { autoUVMaxAngle = value; serializedObjectFieldsDirty = true; } }
        public int								MinimumChartSize				{get { return minimumChartSize; } set { minimumChartSize = value; serializedObjectFieldsDirty = true; } }
        // SerializedObject access Only

        public bool								stitchLightmapSeams				= false;
        public float							scaleInLightmap                 = 1.0f;

		public SerializableUnwrapParam          uvGenerationSettings;
#endif

		public void Reset()
        {
            lightProbeProxyVolumeOverride   = null;
            probeAnchor                     = null;
            motionVectorGenerationMode		= MotionVectorGenerationMode.Object;
            reflectionProbeUsage			= ReflectionProbeUsage.BlendProbes;
            lightProbeUsage					= LightProbeUsage.BlendProbes;
            allowOcclusionWhenDynamic		= true;
            renderingLayerMask              = ~(uint)0;
            receiveGI                       = ReceiveGI.LightProbes;
            castShadows                     = true;
            receiveShadows                  = true;
            subtractiveWorkflow             = false;
            normalSmoothing                 = false;
            normalSmoothingAngle            = 45.0f;
#if UNITY_EDITOR
    		lightmapParameters				= new UnityEditor.LightmapParameters();
            importantGI						= false;
            optimizeUVs						= false;
            ignoreNormalsForChartDetection  = false;
            scaleInLightmap                 = 1.0f;
            autoUVMaxDistance				= 0.5f;
            autoUVMaxAngle					= 89;
            minimumChartSize				= 4;
            stitchLightmapSeams				= false;
            
            if (uvGenerationSettings == null)
            {
                uvGenerationSettings = new SerializableUnwrapParam();
				UnityEditor.UnwrapParam.SetDefaults(out var defaults);
				uvGenerationSettings.angleError = defaults.angleError;
                uvGenerationSettings.areaError = defaults.areaError;
                uvGenerationSettings.hardAngle = defaults.hardAngle;
                uvGenerationSettings.packMarginPixels = LightmapUVSettings.kDefaultPaddingTexels;
            }
#endif
        }
    }


    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    [Icon(kIconBasePath + "csg_model" + kIconExtension)]
    public sealed class ChiselModelComponent : ChiselNodeComponent
    {
        public const string kRenderSettingsName           = nameof(renderSettings);
        public const string kColliderSettingsName         = nameof(colliderSettings);
        public const string kCreateRenderComponentsName   = nameof(CreateRenderComponents);
        public const string kCreateColliderComponentsName = nameof(CreateColliderComponents);
        public const string kVertexChannelMaskName        = nameof(VertexChannelMask);


        public const string kNodeTypeName = "Model";
        public override string ChiselNodeTypeName { get { return kNodeTypeName; } }

        
        public ChiselGeneratedRenderSettings RenderSettings { get { return renderSettings; } }
        public ChiselGeneratedColliderSettings ColliderSettings { get { return colliderSettings; } }

        /// <summary>
        /// The operation of a brush drawn out of one of the model's surfaces when none is chosen: pulled out of the surface
        /// (a positive height) it adds, pushed into it it cuts. With the subtractive workflow the model's brushes are the
        /// empty space, so there it is the other way round.
        /// </summary>
        public CSGOperationType OperationOutOfSurface(float height)
        {
            var pushedIn            = height < 0;
            var subtractiveWorkflow = renderSettings != null && renderSettings.subtractiveWorkflow;
            return pushedIn != subtractiveWorkflow ? CSGOperationType.Subtractive : CSGOperationType.Additive;
        }
        public override CSGTreeNode TopTreeNode { get { return Node; } protected set { Node = (CSGTree)value; } }
		public override bool IsContainer { get { return IsActive; } }
		public bool IsInitialized  { get; private set; } = false;
		public bool IsDefaultModel { get; internal set; } = false;


		[HideInInspector] public ChiselGeneratedObjects generated;
		[HideInInspector] public CSGTree Node;

        // The surfaces of this model connected or disconnected by hand for hotspot mapping (ChiselHotspotLinks)
        [SerializeField, HideInInspector] internal List<ChiselHotspotLink> hotspotLinks = new();

        public ChiselGeneratedColliderSettings colliderSettings;
        public ChiselGeneratedRenderSettings renderSettings;


        public bool               CreateRenderComponents   = true;
        public bool               CreateColliderComponents = true;
        public VertexChannelFlags VertexChannelMask        = VertexChannelFlags.All;

        
        public ChiselModelComponent() : base() { }


        // Will show a warning icon in hierarchy when generator has a problem (do not make this method slow, it is called a lot!)
        public override void GetMessages(IChiselMessageHandler messages)
        {
            const string kModelHasNoChildrenMessage   = kNodeTypeName + " has no children and will not have an effect";
            const string kFailedToGenerateNodeMessage = "Failed to generate internal representation of " + kNodeTypeName + " (this should never happen)";
		    //const string kChildNodesWithProblems    = kNodeTypeName + " has children with errors";

            if (!Node.Valid)
                messages.Warning(kFailedToGenerateNodeMessage);

            // A model makes no sense without any children
            if (hierarchyItem != null && hierarchyItem.Registered)
            {
                if (hierarchyItem.Children.Count == 0)
                    messages.Warning(kModelHasNoChildrenMessage);
            } else
            if (transform.childCount == 0)
                messages.Warning(kModelHasNoChildrenMessage);

            //if (invalidChildNodes.Count > 0)
			//	messages.Warning(kChildNodesWithProblems);
		}

        public override void SetDirty() { if (Node.Valid) Node.SetDirty(); }

        protected override void OnCleanup()
        {
            ModelSettingsStore.Remove(UnityEngine.EntityId.ToULong(GetEntityId()));
            // The generated objects are rebuilt, not undone, so undo doesn't record them, and Unity warns about such
            // children when an undo destroys their model. They go first; their meshes stay, for the renderers that
            // undoing a deletion brings back
            if (generated != null)
                ChiselObjectUtility.SafeDestroy(generated.generatedDataContainer, ignoreHierarchyEvents: true);
            base.OnCleanup();
        }

        internal override CSGTreeNode RebuildTreeNodes()
        {
            if (Node.Valid)
                Debug.LogWarning($"{nameof(ChiselModelComponent)} already has a treeNode, but trying to create a new one?", this);
            var entityId = GetEntityId();
            Node = CSGTree.Create(entityId: entityId);
            ChiselModelManager.Instance.OnTreeCreated(this);
            return Node;
        }		
        
        public override void OnInitialize()
        {
            base.OnInitialize();

			if (colliderSettings == null)
			{
				colliderSettings = new ChiselGeneratedColliderSettings();
				colliderSettings.Reset();
			}

			if (renderSettings == null)
			{
				renderSettings = new ChiselGeneratedRenderSettings();
				renderSettings.Reset();
			}
            UpdateModelSettingsLookup();

			if (generated != null &&
                !generated.generatedDataContainer)
                generated.Destroy();

            generated ??= ChiselGeneratedObjects.Create(gameObject);

#if !UNITY_EDITOR
            // A player has no editor drawing: the renderers draw themselves, debug visualizations never
            if (generated != null && generated.renderables != null)
            {
                foreach (var renderable in generated.renderables)
                {
                    if (renderable == null || !renderable.meshRenderer)
                        continue;
                    renderable.meshRenderer.forceRenderingOff = false;
                    renderable.meshRenderer.enabled = renderable.sharedMesh && renderable.sharedMesh.vertexCount > 0;
                }
            }
            if (generated != null && generated.debugVisualizationRenderables != null)
            {
                foreach (var renderable in generated.debugVisualizationRenderables)
                {
                    if (renderable != null && renderable.meshRenderer)
                        renderable.meshRenderer.enabled = false;
                }
            }
#endif

            // Legacy solution
            if (!IsDefaultModel &&
                name == ChiselModelManager.kGeneratedDefaultModelName)
                IsDefaultModel = true;

			IsInitialized = true;
        }

        void MarkAllBrushesDirty()
        {
            if (!Node.Valid)
                return;

            var stack = new Stack<CSGTreeNode>();
            stack.Push(Node);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!current.Valid)
                    continue;

                switch (current.Type)
                {
                    case CSGNodeType.Brush:
                        ((CSGTreeBrush)current).SetDirty();
                        break;
                    case CSGNodeType.Branch:
                    case CSGNodeType.Tree:
                        for (int i = 0; i < current.Count; i++)
                            stack.Push(current[i]);
                        break;
                }
            }
        }

        internal void UpdateModelSettingsLookup()
        {
            if (renderSettings == null)
            {
                renderSettings = new ChiselGeneratedRenderSettings();
                renderSettings.Reset();
            }

#if UNITY_EDITOR
            // The texels its lightmap coordinates are laid out for (ChiselLightmapUVManager)
            renderSettings.lightmapTexelsPerUnit = ChiselLightmapUVManager.LightmapResolution() * renderSettings.scaleInLightmap;
            renderSettings.lightmapPaddingTexels = (renderSettings.uvGenerationSettings != null) ? renderSettings.uvGenerationSettings.packMarginPixels : LightmapUVSettings.kDefaultPaddingTexels;
            renderSettings.lightmapMaxSize       = ChiselLightmapUVManager.LightmapMaxSize(this, ChiselLightmapUVManager.LightmapAtlasSize());
#endif
            ModelSettingsStore.Set(UnityEngine.EntityId.ToULong(GetEntityId()), new ModelSettings
            {
                SubtractiveWorkflow = renderSettings.subtractiveWorkflow,
                NormalSmoothing = renderSettings.normalSmoothing,
                NormalSmoothingAngle = renderSettings.normalSmoothingAngle,
                LightmapTexelsPerUnit = renderSettings.lightmapTexelsPerUnit,
                LightmapPaddingTexels = renderSettings.lightmapPaddingTexels,
                LightmapMaxSize       = renderSettings.lightmapMaxSize
            });
            // the editor's update builds the meshes again; building them from OnValidate makes Unity warn
            SetDirty();
            MarkAllBrushesDirty();
        }

        protected override void OnValidateState()
        {
            base.OnValidateState();
            UpdateModelSettingsLookup();
        }

        public void SyncModelSettingsStore()
        {
            UpdateModelSettingsLookup();
            if (ChiselModelManager.Instance != null)
                ChiselModelManager.Instance.UpdateModels();
        }

#if UNITY_EDITOR
		[System.NonSerialized] public MaterialPropertyBlock materialPropertyBlock;

        public VisibilityState VisibilityState
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get { return generated.visibilityState; } 
        }
#endif
    }
}
