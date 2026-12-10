using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    // The placement tool for this generator is called "Free Draw", which is where its icon comes from.
    [Icon(kIconBasePath + "free_draw" + kIconExtension)]
    public sealed class ChiselExtrudedShapeComponent : ChiselBranchGeneratorComponent<Core.ChiselExtrudedShape, ChiselExtrudedShapeDefinition>, IChiselShapeSides
    {
        public const string kNodeTypeName = Core.ChiselExtrudedShapeDefinition.kNodeTypeName;
        public override string ChiselNodeTypeName { get { return kNodeTypeName; } }

        // its number of parts depends on its settings
        public override bool HasMaterialPresets => false;

        #region Properties
        public ChiselPath Path
        {
            get { return definition.path; }
            set
            {
                if (value == definition.path)
                    return;

                definition.path = value;

                OnValidateState();
            }
        }
        
        public Curve2D Shape
        {
            get { return definition.shape; }
            set
            {
                if (value == definition.shape)
                    return;

                definition.shape = value;

                OnValidateState();
            }
        }

        // after the bottom and the top
        public int FirstSideSurface => 2;
        #endregion
    }
}
