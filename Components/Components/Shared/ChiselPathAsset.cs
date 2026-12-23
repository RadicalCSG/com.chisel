using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>A path saved as an asset, for any number of generators to use</summary>
    [CreateAssetMenu(fileName = "Path", menuName = "Chisel/Path")]
    [Icon(ChiselNodeComponent.kIconBasePath + "shared_path" + ChiselNodeComponent.kIconExtension)]
    [HelpURL(ChiselNodeComponent.kDocumentationBaseURL + "Path" + ChiselNodeComponent.kDocumentationExtension)]
    public sealed class ChiselPathAsset : ScriptableObject, IChiselSharedPath
    {
        [SerializeField] ChiselPath path = new(ChiselPath.Default);
        [SerializeField, Tooltip("Where it can be changed: by the handles of every generator using it too, or only here")] ChiselEditableFrom editableFrom;

        public ChiselPath Path
        {
            get => path;
            set { path = value; OnValidate(); }
        }

        public ChiselEditableFrom EditableFrom { get => editableFrom; set => editableFrom = value; }

        void OnValidate()
        {
            path ??= new ChiselPath(ChiselPath.Default);
            path.UpgradeIfNecessary();
            ChiselSharedData.NotifyChanged(this);
        }
    }
}
