using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    public enum PreviewMesh { Sphere, Cube, Plane, Cylinder, Capsule }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class PreviewTextureManager
    {
        const string kPreviewMeshKey = "Chisel.MaterialPreviewMesh";
        static readonly string[] kMeshNames = { "New-Sphere.fbx", "Cube.fbx", "Quad.fbx", "New-Cylinder.fbx", "New-Capsule.fbx" };

        // The shape every material preview shows, remembered across sessions
        public static PreviewMesh Mesh
        {
            get => (PreviewMesh)Mathf.Clamp(EditorPrefs.GetInt(kPreviewMeshKey, 0), 0, kMeshNames.Length - 1);
            set
            {
                if (value == Mesh)
                    return;
                EditorPrefs.SetInt(kPreviewMeshKey, (int)value);
                Clear();
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
        }

        static PreviewRenderUtility previewUtility;

        public static void CleanUp()
        {
            if (previewUtility != null)
            {
                previewUtility.Cleanup();
                previewUtility = null;
            }
            Clear();
            s_NeedsRepaint = false;
        }

        public static void Clear()
        {
            foreach (var preview in s_MaterialTextures.Values)
            {
                if (preview.texture)
                    UnityEngine.Object.DestroyImmediate(preview.texture);
            }
            s_MaterialTextures.Clear();
        }

        private static void Init()
        {
            if (previewUtility != null)
                return;
            previewUtility = new PreviewRenderUtility();
            AssemblyReloadEvents.beforeAssemblyReload -= CleanUp;
            AssemblyReloadEvents.beforeAssemblyReload += CleanUp;
        }

        class Styles { public readonly GUIStyle background = new GUIStyle("CurveEditorBackground"); };
        static Styles s_Styles;

        // What a preview shows: surfaces that show the same share its texture, others have their own
        readonly struct PreviewKey : System.IEquatable<PreviewKey>
        {
            readonly EntityId material;
            readonly Vector3  direction;
            readonly Vector2  size;

            public PreviewKey(Material material, Vector3 direction, Vector2 size)
            {
                this.material  = material.GetEntityId();
                this.direction = direction;
                this.size      = size;
            }

            public bool Equals(PreviewKey other) => material.Equals(other.material) && direction.Equals(other.direction) && size.Equals(other.size);
            public override bool Equals(object other) => other is PreviewKey key && Equals(key);
            public override int GetHashCode() => System.HashCode.Combine(material, direction, size);
        }

        struct Preview
        {
            public Texture2D texture;
            public int       material;  // what the material was like, its parents' values included
            public uint      imports;   // and what it uses: any import can change its textures or shader
            public uint      lastUsed;

            public bool IsOf(Material shown)
            {
                return texture && material == ChiselMaterialThumbnail.VersionOf(shown) && imports == AssetDatabase.GlobalArtifactDependencyVersion;
            }
        }

        // Turning a preview renders one for every step: the ones used longest ago make room
        internal const int kMostPreviews = 64;
        internal static int PreviewCount => s_MaterialTextures.Count;

        readonly static Dictionary<PreviewKey, Preview> s_MaterialTextures = new();
        static uint s_UseCount;
        static bool s_NeedsRepaint;


        static readonly Mesh[] s_Meshes = new Mesh[kMeshNames.Length];
        static Mesh GetPreviewMesh()
        {
            var index = (int)Mesh;
            if (!s_Meshes[index])
                s_Meshes[index] = Resources.GetBuiltinResource<Mesh>(kMeshNames[index]);
            return s_Meshes[index];
        }

        static Texture GetPreviewTexture(PreviewRenderUtility previewUtility, Vector2 previewDir, Rect region, Material material)
        {
            s_Styles ??= new Styles();

            var mesh        = GetPreviewMesh();
            var camera      = previewUtility.camera;

            var bounds      = mesh.bounds;
            var halfSize    = bounds.extents.magnitude;
            var distance    = 2.5f * halfSize;

            camera.transform.position   = -Vector3.forward * distance;
            camera.transform.rotation   = Quaternion.identity;
            camera.nearClipPlane        = distance - halfSize * 1.1f;
            camera.farClipPlane         = distance + halfSize * 1.1f;
            camera.fieldOfView          = 30.0f;
            camera.orthographicSize     = 1.0f;
            camera.clearFlags           = CameraClearFlags.Nothing;

            previewUtility.lights[0].intensity = 1.0f;
            previewUtility.lights[0].transform.rotation = Quaternion.Euler(40f, 40f, 0);
            previewUtility.lights[1].intensity = 1.0f;

            previewUtility.BeginStaticPreview(region);

            var fog = RenderSettings.fog;
            Unsupported.SetRenderSettingsUseFogNoDirty(false);
            camera.Render();
            Unsupported.SetRenderSettingsUseFogNoDirty(fog);

            // a plane faces the camera: it turns in place and tilts, never showing its back
            var rot = Mesh == PreviewMesh.Plane ? Quaternion.Euler(previewDir.y, 0, 0) * Quaternion.Euler(0, 0, previewDir.x)
                                                : Quaternion.Euler(previewDir.y, 0, 0) * Quaternion.Euler(0, previewDir.x, 0);
            var pos = rot * (-bounds.center);

            previewUtility.DrawMesh(mesh, pos, rot, material, 0);
            previewUtility.Render(true, false);
            return previewUtility.EndStaticPreview();
        }

        // Returns the material's preview from this direction and of this size, rendered on a repaint when there is none yet
        // or the material changed
        public static Texture2D GetPreviewTexture(Rect region, Vector3 direction, Material material)
        {
            if (!material)
                return null;

            var key = new PreviewKey(material, direction, region.size);
            if (s_MaterialTextures.TryGetValue(key, out var preview) && preview.IsOf(material))
            {
                preview.lastUsed = ++s_UseCount;
                s_MaterialTextures[key] = preview;
                return preview.texture;
            }

            if (Event.current != null && Event.current.type == EventType.Repaint)
                return Render(key, material, direction, region.size);

            s_NeedsRepaint = true;
            return preview.texture;
        }

        static Texture2D Render(in PreviewKey key, Material material, Vector3 direction, Vector2 size)
        {
            Init();
            var texture = GetPreviewTexture(previewUtility, direction, new Rect(Vector2.zero, size), material) as Texture2D;
            if (!texture)
                return null;
            Remove(key);
            if (s_MaterialTextures.Count >= kMostPreviews)
                RemoveLeastRecentlyUsed();
            s_MaterialTextures[key] = new Preview
            {
                texture   = texture,
                material  = ChiselMaterialThumbnail.VersionOf(material),
                imports   = AssetDatabase.GlobalArtifactDependencyVersion,
                lastUsed  = ++s_UseCount
            };
            return texture;
        }

        static void RemoveLeastRecentlyUsed()
        {
            PreviewKey oldest = default;
            uint longestAgo = 0;
            foreach (var pair in s_MaterialTextures)
            {
                // unsigned, so it holds when the count wraps
                var ago = unchecked(s_UseCount - pair.Value.lastUsed);
                if (ago < longestAgo)
                    continue;
                longestAgo = ago;
                oldest = pair.Key;
            }
            Remove(oldest);
        }

        static void Remove(in PreviewKey key)
        {
            if (s_MaterialTextures.Remove(key, out var preview) && preview.texture)
                UnityEngine.Object.DestroyImmediate(preview.texture);
        }

        // Whether a preview is still to be rendered, which the next repaint does
        public static bool Update()
        {
            var needsRepaint = s_NeedsRepaint;
            if (Event.current.type == EventType.Repaint)
                s_NeedsRepaint = false;
            return needsRepaint;
        }
    }
}
