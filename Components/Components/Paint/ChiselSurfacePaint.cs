using System;
using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>
    /// The paint of one surface of a generator in one vertex attribute: a grid of values in the surface's plane, in the
    /// generator's own space. Grid point (i, j) is at <c>origin + i * cellU + j * cellV</c>; <see cref="values"/> holds
    /// them row by row along cellU, each as only the components the paint has (x, y, z, w in that order). The cells are
    /// also how finely the surface is cut to show the paint.
    /// </summary>
    [Serializable]
    public sealed class ChiselSurfacePaint
    {
        /// <summary>The surface, as the generator's surface array numbers it</summary>
        public int                      surfaceIndex;
        public ChiselPaintAttribute     attribute;
        public ChiselPaintComponents    components;
        public Vector4                  defaultValue;
        public Vector3                  origin;
        public Vector3                  cellU;
        public Vector3                  cellV;
        public Vector2Int               resolution;
        /// <summary>The surface's paint spacing the grid was made for (its cells are larger when that would have been
        /// too many points); 0 when not known</summary>
        public float                    spacing;
        public float[]                  values = Array.Empty<float>();

        /// <summary>A grid of resolution points from origin along cellU and cellV, every point at the default</summary>
        public static ChiselSurfacePaint Create(int surfaceIndex, ChiselPaintAttribute attribute, ChiselPaintComponents components,
                                                Vector4 defaultValue, Vector3 origin, Vector3 cellU, Vector3 cellV, Vector2Int resolution)
        {
            resolution = Vector2Int.Max(resolution, Vector2Int.one);
            var paint = new ChiselSurfacePaint
            {
                surfaceIndex = surfaceIndex,
                attribute    = attribute,
                components   = components,
                defaultValue = defaultValue,
                origin       = origin,
                cellU        = cellU,
                cellV        = cellV,
                resolution   = resolution
            };
            paint.values = new float[paint.PointCount * paint.Stride];
            for (int i = 0; i < paint.PointCount; i++)
                paint[i] = defaultValue;
            return paint;
        }

        /// <summary>How many values each grid point has: one per component</summary>
        public int Stride => Unity.Mathematics.math.countbits((int)components & 15);

        public int PointCount => Mathf.Max(resolution.x, 0) * Mathf.Max(resolution.y, 0);

        public bool IsValid => resolution.x > 0 && resolution.y > 0 && Stride > 0 && values != null && values.Length == PointCount * Stride;

        /// <summary>Whether every grid point has the same value: the surface is painted alike all over (its first point's
        /// value), or not at all when that's the default</summary>
        public bool IsUniform
        {
            get
            {
                if (!IsValid)
                    return false;
                var stride = Stride;
                for (int at = stride; at < values.Length; at += stride)
                {
                    for (int c = 0; c < stride; c++)
                    {
                        if (values[at + c] != values[c])
                            return false;
                    }
                }
                return true;
            }
        }

        /// <summary>A grid point's value, the default in the components the paint doesn't have</summary>
        public Vector4 this[int point]
        {
            get
            {
                var value = defaultValue;
                var at = point * Stride;
                for (int c = 0; c < 4; c++)
                {
                    if (((int)components & (1 << c)) != 0)
                        value[c] = values[at++];
                }
                return value;
            }
            set
            {
                var at = point * Stride;
                for (int c = 0; c < 4; c++)
                {
                    if (((int)components & (1 << c)) != 0)
                        values[at++] = value[c];
                }
            }
        }

        public Vector4 this[int i, int j]
        {
            get => this[j * resolution.x + i];
            set => this[j * resolution.x + i] = value;
        }

        /// <summary>The paint takes more components, each at value at every grid point</summary>
        public void AddComponents(ChiselPaintComponents added, Vector4 value)
        {
            added &= ~components;
            if (added == ChiselPaintComponents.None)
                return;
            var points = new Vector4[PointCount];
            for (int i = 0; i < points.Length; i++)
                points[i] = this[i];
            defaultValue = ChiselPaintLayer.Apply(value, defaultValue, added);
            components |= added;
            values = new float[PointCount * Stride];
            for (int i = 0; i < points.Length; i++)
                this[i] = ChiselPaintLayer.Apply(value, points[i], added);
        }

        /// <summary>The paint at a point (in the generator's space), between the four grid points round it; the grid is
        /// projected along its plane's normal, and a point beyond it takes the nearest edge's paint</summary>
        public Vector4 Sample(Vector3 point)
        {
            if (!IsValid)
                return defaultValue;
            var offset = point - origin;
            var uu = Vector3.Dot(cellU, cellU);
            var uv = Vector3.Dot(cellU, cellV);
            var vv = Vector3.Dot(cellV, cellV);
            var determinant = uu * vv - uv * uv;
            if (!(Mathf.Abs(determinant) > 1e-12f))
                return defaultValue;
            var du = Vector3.Dot(offset, cellU);
            var dv = Vector3.Dot(offset, cellV);
            var x = Mathf.Clamp((vv * du - uv * dv) / determinant, 0, resolution.x - 1);
            var y = Mathf.Clamp((uu * dv - uv * du) / determinant, 0, resolution.y - 1);
            var i = Mathf.Min((int)x, Mathf.Max(resolution.x - 2, 0));
            var j = Mathf.Min((int)y, Mathf.Max(resolution.y - 2, 0));
            var i1 = Mathf.Min(i + 1, resolution.x - 1);
            var j1 = Mathf.Min(j + 1, resolution.y - 1);
            var bottom = Vector4.Lerp(this[i, j],  this[i1, j],  x - i);
            var top    = Vector4.Lerp(this[i, j1], this[i1, j1], x - i);
            return Vector4.Lerp(bottom, top, y - j);
        }
    }
}
