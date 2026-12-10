using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    [Icon(kIconBasePath + "cylinder" + kIconExtension)]
    public sealed class ChiselCylinderComponent : ChiselBranchGeneratorComponent<Core.ChiselCylinder, ChiselCylinderDefinition>
    {
        public const string kNodeTypeName = Core.ChiselCylinderDefinition.kNodeTypeName;
        public override string ChiselNodeTypeName { get { return kNodeTypeName; } }

        // its number of parts depends on its settings
        public override bool HasMaterialPresets => false;

        #region Properties
        public CylinderShapeType Type
        {
            get { return definition.settings.type; }
            set { if (value == definition.settings.type) return; definition.settings.type = value; OnValidateState(); }
        }

        public float Height
        {
            get { return definition.settings.height; }
            set { if (value == definition.settings.height) return; definition.settings.height = value; OnValidateState(); }
        }

        public float TopHeight
        {
            get { return definition.settings.height + definition.settings.bottomOffset; }
            set { if (value == definition.settings.height - definition.settings.bottomOffset) return; definition.settings.height = value - definition.settings.bottomOffset; OnValidateState(); }
        }

        public float BottomHeight
        {
            get { return definition.settings.bottomOffset; }
            set { if (value == definition.settings.bottomOffset) return; definition.settings.bottomOffset = value; OnValidateState(); }
        }

        public float TopDiameterX
        {
            get { return definition.settings.TopDiameterX; }
            set { if (value == definition.settings.TopDiameterX) return; definition.settings.TopDiameterX = value; OnValidateState(); }
        }

        public float TopDiameterZ
        {
            get { return definition.settings.TopDiameterZ; }
            set { if (value == definition.settings.TopDiameterZ) return; definition.settings.TopDiameterZ = value; OnValidateState(); }
        }
        
        public float Diameter
        {
            get { return definition.settings.Diameter; }
            set { if (value == definition.settings.Diameter) return; definition.settings.Diameter = value; OnValidateState(); }
        }
        
        public float DiameterX
        {
            get { return definition.settings.DiameterX; }
            set { if (value == definition.settings.DiameterX) return; definition.settings.DiameterX = value; OnValidateState(); }
        }
        
        public float DiameterZ
        {
            get { return definition.settings.DiameterZ; }
            set { if (value == definition.settings.DiameterZ) return; definition.settings.DiameterZ = value; OnValidateState(); }
        }

        public float BottomDiameterX
        {
            get { return definition.settings.BottomDiameterX; }
            set { if (value == definition.settings.BottomDiameterX) return; definition.settings.BottomDiameterX = value; OnValidateState(); }
        }

        public float BottomDiameterZ
        {
            get { return definition.settings.BottomDiameterZ; }
            set { if (value == definition.settings.BottomDiameterZ) return; definition.settings.BottomDiameterZ = value; OnValidateState(); }
        }

        public float Rotation
        {
            get { return definition.settings.rotation; }
            set { if (value == definition.settings.rotation) return; definition.settings.rotation = value; OnValidateState(); }
        }
        
        public bool IsElliptical
        {
            get { return definition.settings.IsElliptical; }
            set { if (value == definition.settings.IsElliptical) return; definition.settings.IsElliptical = value; OnValidateState(); }
        }
        
        // Whether its sides are smoothed where they meet (Mixed when their surfaces' smoothing groups are set by hand)
        public Smoothing Smoothing
        {
            get { return definition.settings.Sides(SmoothingSurfaces); }
            set { SetSmoothing(surfaces => definition.settings.SetSides(surfaces, value)); }
        }

        public int Sides
        {
            get { return definition.settings.sides; }
            set { if (value == definition.settings.sides) return; definition.settings.sides = value; OnValidateState(); }
        }
        #endregion
    }
}