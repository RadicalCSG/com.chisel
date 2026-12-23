using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    // The placement tool for this generator is called "Free Draw", which is where its icon comes from.
    [Icon(kIconBasePath + "free_draw" + kIconExtension)]
    public sealed class ChiselExtrudedShapeComponent : ChiselBranchGeneratorComponent<Core.ChiselExtrudedShape, ChiselExtrudedShapeDefinition>, IChiselShapeSides, IChiselUsesPath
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

                ChiselSharedData.SetPath(this, value);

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

                ChiselSharedData.SetShape(this, value);

                OnValidateState();
            }
        }

        // a shared shape this one takes its shape from, null for its own
        [SerializeField, HideInInspector] Object sharedShape;
        public Object SharedShape
        {
            get { return sharedShape; }
            set { var shared = value is IChiselSharedShape ? value : null; if (shared == sharedShape) return; sharedShape = shared; OnValidateState(); }
        }
        ref Curve2D IChiselUsesShape.ShapeStorage => ref definition.shape;

        // a shared path this one takes its path from, null for its own
        [SerializeField, HideInInspector] Object sharedPath;
        public Object SharedPath
        {
            get { return sharedPath; }
            set { var shared = value is IChiselSharedPath ? value : null; if (shared == sharedPath) return; sharedPath = shared; OnValidateState(); }
        }
        ref ChiselPath IChiselUsesPath.PathStorage => ref definition.path;

        // after the bottom and the top
        public int FirstSideSurface => 2;

        [SerializeField, HideInInspector] int[] sideIDs;
        int[] IChiselShapeSides.SideIDs { get => sideIDs; set => sideIDs = value; }
        #endregion
    }
}
