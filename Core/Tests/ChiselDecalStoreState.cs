using System.Reflection;
using System.Text;
using Unity.Collections;

namespace Chisel.Core.Tests
{
    /// <summary>All the decal store keeps of a tree's decals, as text to compare</summary>
    internal static class ChiselDecalStoreState
    {
        public static string Of(CSGTree tree)
        {
            var data = ChiselTreeLookup.Value[tree];
            data.lastJobHandle.Complete();
            var text = new StringBuilder();
            Add(text, "instances", data.decalInstances);
            Add(text, "sequences", data.decalSequences);
            Add(text, "bounds", data.decalBounds);
            Add(text, "targets", data.decalTargets);
            Add(text, "shape edges", data.decalShapeEdges);
            Add(text, "volumes", data.decalVolumes);
            Add(text, "volume bounds", data.decalVolumeBounds);
            Add(text, "volume targets", data.decalVolumeTargets);
            Add(text, "volume walls", data.decalVolumeWalls);
            text.Append("transparent cuts ").Append(data.transparentCutDecals);
            return text.ToString();
        }

        static void Add<T>(StringBuilder text, string name, NativeList<T> list) where T : unmanaged
        {
            for (int i = 0; i < list.Length; i++)
            {
                text.Append(name).Append(' ').Append(i).Append(':');
                AddValue(text, list[i]);
                text.Append('\n');
            }
        }

        static void AddValue(StringBuilder text, object value)
        {
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum)
            {
                text.Append(' ').Append(value is float f ? f.ToString("R") : value is double d ? d.ToString("R") : value.ToString());
                return;
            }
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                text.Append(' ').Append(field.Name);
                AddValue(text, field.GetValue(value));
            }
        }
    }
}
