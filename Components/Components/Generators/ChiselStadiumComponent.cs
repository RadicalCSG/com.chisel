using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    [Icon(kIconBasePath + "stadium" + kIconExtension)]
    public sealed class ChiselStadiumComponent : ChiselBrushGeneratorComponent<ChiselStadiumDefinition, Core.ChiselStadium>
    {
        public const string kNodeTypeName = Core.ChiselStadiumDefinition.kNodeTypeName;
        public override string ChiselNodeTypeName { get { return kNodeTypeName; } }

        #region Properties
        public Vector3 Origin
        {
            get { return definition.settings.origin; }
            set { if ((Vector3)definition.settings.origin == value) return; definition.settings.origin = value; OnValidateState(); }
        }

        public float Width
        {
            get { return definition.settings.width; }
            set { if (definition.settings.width == value) return; definition.settings.width = value; OnValidateState(); }
        }

        public float Height
        {
            get { return definition.settings.height; }
            set { if (definition.settings.height == value) return; definition.settings.height = value; OnValidateState(); }
        }

        public float Length
        {
            get { return definition.settings.length; }
            set { if (definition.settings.length == value) return; definition.settings.length = value; OnValidateState(); }
        }

        public float BackLength
        {
            get { return definition.settings.backLength; }
            set { if (definition.settings.backLength == value) return; definition.settings.backLength = value; OnValidateState(); }
        }

        public float FrontLength
        {
            get { return definition.settings.frontLength; }
            set { if (definition.settings.frontLength == value) return; definition.settings.frontLength = value; OnValidateState(); }
        }

        public int BackSides
        {
            get { return definition.settings.backSides; }
            set { if (definition.settings.backSides == value) return; definition.settings.backSides = value; OnValidateState(); }
        }

        public int FrontSides
        {
            get { return definition.settings.frontSides; }
            set { if (definition.settings.frontSides == value) return; definition.settings.frontSides = value; OnValidateState(); }
        }
        #endregion
    }
}
