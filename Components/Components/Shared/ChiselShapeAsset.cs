using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>A 2D shape saved as an asset, for any number of generators to use</summary>
    [CreateAssetMenu(fileName = "2D Shape", menuName = "Chisel/2D Shape")]
    [Icon(ChiselNodeComponent.kIconBasePath + "shared_shape" + ChiselNodeComponent.kIconExtension)]
    [HelpURL(ChiselNodeComponent.kDocumentationBaseURL + "2D Shape" + ChiselNodeComponent.kDocumentationExtension)]
    public sealed class ChiselShapeAsset : ScriptableObject, IChiselSharedShape
    {
        [SerializeField] Curve2D shape = ChiselExtrudedShapeDefinition.DefaultShape;
        [SerializeField, Tooltip("Where it can be changed: by the handles of every generator using it too, or only here")] ChiselEditableFrom editableFrom;

        public Curve2D Shape
        {
            get => shape;
            set { shape = value; OnValidate(); }
        }

        public ChiselEditableFrom EditableFrom { get => editableFrom; set => editableFrom = value; }

        void OnValidate()
        {
            shape ??= ChiselExtrudedShapeDefinition.DefaultShape;
            shape.Validate();
            ChiselSharedData.NotifyChanged(this);
        }
    }
}
