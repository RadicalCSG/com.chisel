using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    [Icon(kIconBasePath + "hemisphere" + kIconExtension)]
    public sealed class ChiselHemisphereComponent : ChiselBrushGeneratorComponent<ChiselHemisphereDefinition, Core.ChiselHemisphere>
    {
        public const string kNodeTypeName = Core.ChiselHemisphereDefinition.kNodeTypeName;
        public override string ChiselNodeTypeName { get { return kNodeTypeName; } }

        #region Properties
        public Vector3 DiameterXYZ
        {
            get { return definition.settings.diameterXYZ; }
            set { if ((Vector3)definition.settings.diameterXYZ == value) return; definition.settings.diameterXYZ = value; OnValidateState(); }
        }

        public float Height
        {
            get { return definition.settings.diameterXYZ.y; }
            set { if (definition.settings.diameterXYZ.y == value) return; definition.settings.diameterXYZ.y = value; OnValidateState(); }
        }

        public float DiameterX
        {
            get { return definition.settings.diameterXYZ.x; }
            set { if (definition.settings.diameterXYZ.x == value) return; definition.settings.diameterXYZ.x = value; OnValidateState(); }
        }

        public float DiameterZ
        {
            get { return definition.settings.diameterXYZ.z; }
            set { if (definition.settings.diameterXYZ.z == value) return; definition.settings.diameterXYZ.z = value; OnValidateState(); }
        }

        public int HorizontalSegments
        {
            get { return definition.settings.horizontalSegments; }
            set { if (value == definition.settings.horizontalSegments) return; definition.settings.horizontalSegments = value; OnValidateState(); }
        }

        public int VerticalSegments
        {
            get { return definition.settings.verticalSegments; }
            set { if (value == definition.settings.verticalSegments) return; definition.settings.verticalSegments = value; OnValidateState(); }
        }

        public SphereShape Shape
        {
            get { return definition.settings.shape; }
            set { if (value == definition.settings.shape) return; definition.settings.shape = value; OnValidateState(); }
        }

        public int CubeSegments
        {
            get { return definition.settings.cubeSegments; }
            set { if (value == definition.settings.cubeSegments) return; definition.settings.cubeSegments = value; OnValidateState(); }
        }

        // Whether its rounded faces are smoothed where they meet (Mixed when their surfaces' smoothing groups are set by hand)
        public Smoothing Smoothing
        {
            get { return definition.settings.Round(SmoothingSurfaces); }
            set { SetSmoothing(surfaces => definition.settings.SetRound(surfaces, value)); }
        }

        public DomeLayout TextureLayout
        {
            get { return definition.settings.textureLayout; }
            set { if (value == definition.settings.textureLayout) return; definition.settings.textureLayout = value; OnValidateState(); }
        }

        public bool FitTexture
        {
            get { return definition.settings.fitTexture; }
            set { if (value == definition.settings.fitTexture) return; definition.settings.fitTexture = value; OnValidateState(); }
        }

        public int RepeatsAcross
        {
            get { return definition.settings.repeatsAcross; }
            set { if (value == definition.settings.repeatsAcross) return; definition.settings.repeatsAcross = value; OnValidateState(); }
        }

        public int RepeatsUp
        {
            get { return definition.settings.repeatsUp; }
            set { if (value == definition.settings.repeatsUp) return; definition.settings.repeatsUp = value; OnValidateState(); }
        }
        #endregion
    }
}
