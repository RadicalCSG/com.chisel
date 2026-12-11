using System;

namespace Chisel.Components
{
    /// <summary>
    /// A surface of a generator, as its surface definition numbers them: what its material, UV and details are kept for.
    /// The generator spreads it over as many brush faces as it makes with it (a <see cref="SurfaceReference"/> is one of
    /// those), and it stays the same surface when the generator makes other brushes.
    /// </summary>
    [Serializable]
    public struct GeneratorSurface : IEquatable<GeneratorSurface>
    {
        public ChiselGeneratorComponent generator;
        public int                      descriptionIndex;

        public GeneratorSurface(ChiselGeneratorComponent generator, int descriptionIndex)
        {
            this.generator        = generator;
            this.descriptionIndex = descriptionIndex;
        }

        // the same component, also once it is destroyed (Unity's == would make every destroyed one equal)
        public readonly bool Equals(GeneratorSurface other) => ReferenceEquals(generator, other.generator) && descriptionIndex == other.descriptionIndex;
        public override readonly bool Equals(object obj) => obj is GeneratorSurface other && Equals(other);
        public override readonly int GetHashCode() => HashCode.Combine(ReferenceEquals(generator, null) ? 0 : generator.GetHashCode(), descriptionIndex);
        public static bool operator ==(GeneratorSurface left, GeneratorSurface right) => left.Equals(right);
        public static bool operator !=(GeneratorSurface left, GeneratorSurface right) => !left.Equals(right);
    }
}
