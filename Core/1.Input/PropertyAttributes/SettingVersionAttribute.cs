using System;

namespace Chisel.Core
{
    // A tool setting whose default or meaning changed: it is saved under a name with its version, so what was saved
    // under an earlier version isn't read (and is removed) and the new default is used
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SettingVersionAttribute : Attribute
    {
        public readonly int version;
        public SettingVersionAttribute(int version) { this.version = version; }
    }
}
