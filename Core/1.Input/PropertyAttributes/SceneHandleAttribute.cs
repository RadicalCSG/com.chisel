using System;
using System.Reflection;

namespace Chisel.Core
{
    // A generator setting that a handle changes in the scene view while the generator is edited (its OnEdit): it is
    // changed where it is seen, so the settings shown beside the scene view leave it out
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SceneHandleAttribute : Attribute
    {
        /// <summary>Whether the setting at this path in settings of this type is marked: "stairs.bounds" is bounds in the
        /// settings' stairs</summary>
        public static bool IsDefined(Type settingsType, string path)
        {
            if (settingsType == null || string.IsNullOrEmpty(path))
                return false;
            var type  = settingsType;
            var start = 0;
            while (true)
            {
                var end   = path.IndexOf('.', start);
                var name  = end < 0 ? path.Substring(start) : path.Substring(start, end - start);
                var field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (field == null)
                    return false;
                if (end < 0)
                    return field.IsDefined(typeof(SceneHandleAttribute), true);
                type  = field.FieldType;
                start = end + 1;
            }
        }
    }
}
