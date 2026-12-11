using System.Collections.Generic;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The surfaces that can be seen in a rectangle of a camera's view: what picking draws is drawn for just that
    // rectangle, and each pixel says which surface is nearest there. As when clicking, only Chisel's surfaces hide others
    internal static class ChiselVisibleSurfaces
    {
        // A rectangle of the Scene view's GUI in the camera's viewport (0 to 1, from the bottom left), at least a pixel
        internal static Rect ViewportRect(Camera camera, Rect guiRect)
        {
            var a   = HandleUtility.GUIPointToScreenPixelCoordinate(guiRect.min);
            var b   = HandleUtility.GUIPointToScreenPixelCoordinate(guiRect.max);
            var min = Vector2.Min(a, b);
            var max = Vector2.Max(Vector2.Max(a, b), min + Vector2.one);
            min = camera.ScreenToViewportPoint(min);
            max = camera.ScreenToViewportPoint(max);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // The camera's projection, with the rectangle of its viewport filling the view
        static Matrix4x4 ProjectionOf(Camera camera, Rect viewport)
        {
            var zoom = Matrix4x4.identity;
            zoom.m00 = 1 / viewport.width;
            zoom.m11 = 1 / viewport.height;
            zoom.m03 = (1 - viewport.xMin - viewport.xMax) / viewport.width;
            zoom.m13 = (1 - viewport.yMin - viewport.yMax) / viewport.height;
            return zoom * camera.projectionMatrix;
        }

        static bool IsPickable(GameObject gameObject)
        {
            return ((1 << gameObject.layer) & Tools.visibleLayers & ~Tools.lockedLayers) != 0 &&
                   !SceneVisibilityManager.instance.IsPickingDisabled(gameObject);
        }

        // The surfaces that can be seen, with everything that's drawn of them, also where it's hidden, inside the rectangle
        internal static void FindInside(Camera camera, Rect viewport, HashSet<SurfaceReference> found)
        {
            Find(camera, viewport, found);

            var generators = new HashSet<ChiselGeneratorComponent>();
            var surfaces   = new HashSet<GeneratorSurface>();
            foreach (var face in found)
            {
                generators.Add(face.node);
                surfaces.Add(face.GeneratorSurface);
            }

            var worldToClip = camera.projectionMatrix * camera.worldToCameraMatrix;
            var faces       = new List<SurfaceReference>();
            var vertices    = new List<Vector3>();
            foreach (var generator in generators)
            {
                faces.Clear();
                ChiselSurfaceSelectionManager.GetAllSurfaceReferences(generator, faces);
                foreach (var face in faces)
                {
                    if (!surfaces.Contains(face.GeneratorSurface))
                        continue;
                    vertices.Clear();
                    ChiselSceneQuery.GetDrawnVertices(face, vertices);
                    if (!AreInside(worldToClip, viewport, vertices))
                        surfaces.Remove(face.GeneratorSurface);
                }
            }
            found.RemoveWhere(face => !surfaces.Contains(face.GeneratorSurface));
        }

        static bool AreInside(Matrix4x4 worldToClip, Rect viewport, List<Vector3> vertices)
        {
            foreach (var vertex in vertices)
            {
                var clip = worldToClip * new Vector4(vertex.x, vertex.y, vertex.z, 1);
                // behind the camera
                if (clip.w <= 0)
                    return false;
                var x = (clip.x / clip.w + 1) * 0.5f;
                var y = (clip.y / clip.w + 1) * 0.5f;
                if (x < viewport.xMin || x > viewport.xMax || y < viewport.yMin || y > viewport.yMax)
                    return false;
            }
            return true;
        }

        // The surfaces that can be seen in the rectangle, also when only part of them is in it
        internal static void Find(Camera camera, Rect viewport, HashSet<SurfaceReference> found)
        {
            viewport = Rect.MinMaxRect(Mathf.Clamp01(viewport.xMin), Mathf.Clamp01(viewport.yMin), Mathf.Clamp01(viewport.xMax), Mathf.Clamp01(viewport.yMax));
            if (viewport.width <= 0 || viewport.height <= 0)
                return;
            var width  = Mathf.Max(1, Mathf.CeilToInt(viewport.width  * camera.pixelWidth));
            var height = Mathf.Max(1, Mathf.CeilToInt(viewport.height * camera.pixelHeight));

            var selectionOffsets = new List<SelectionOffset>();
            var ids    = new HashSet<int>();
            var active = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 32, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(width, height, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave };
            GL.PushMatrix();
            try
            {
                RenderTexture.active = target;
                GL.LoadProjectionMatrix(ProjectionOf(camera, viewport));
                GL.modelview = camera.worldToCameraMatrix;
                GL.Clear(true, true, Color.clear);
                // 0 is where there's nothing
                ChiselRenderObjects.RenderPickingModels(IsPickable, 1, selectionOffsets);

                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                var last = 0;
                foreach (var id in pixels.GetRawTextureData<int>())
                {
                    if (id == last)
                        continue;
                    last = id;
                    ids.Add(id);
                }
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
            }

            var cameraTransform = camera.transform;
            foreach (var id in ids)
            {
                if (ChiselSelectionManager.TryGetPicked(selectionOffsets, id, cameraTransform.position + cameraTransform.forward, cameraTransform.position, out var intersection) &&
                    ChiselClickSelectionManager.FindSurfaceReference(intersection, out var surface))
                    found.Add(surface);
            }
        }
    }
}
