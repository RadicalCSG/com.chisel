# Changelog

## 0.9.3-preview
- Paint displacement: the paint tool raises and lowers a box's or brush's surfaces, and the brush follows as columns that add to it or cut into it, with smooth normals and the surface's texture coordinates
- Painting a displaced surface rebuilds only what the dab changed
- Undoing a paint stroke on a displaced box no longer throws an exception
- A shape's corners on its surface's edges stay on them when the brush is resized or skewed; drawing and dragging corners snaps them to the surface's corners and edges, and corners can be added and taken away
- A shape on a surface moves along it with surface-space arrows and a square between them, whatever the handle rotation
- The hotspot mapping draws no border round an opaque decal unless the decal's Hotspot Border is on
- With the GPU Resident Drawer on, adding many brushes at once no longer draws missing meshes (invalid Mesh ID errors, walls without shadows or not drawn)
- A trim decal or anything else that looks at a brush made this update no longer logs "Invalid ID 0"
- A decal and the surface round it keep no corners where the surface's triangles crossed the decal's outline, and the squares of a surface keep their diagonal however the cuts round them change
- Draw shapes on surfaces with the Polygon Decal tool: click a shape's corners on a surface, snapped to its grid, and it becomes a region of that surface with its own material (a polygon decal of the surface's brush)
- A shape on a surface can be extruded out of it or pushed into it, as a brush that adds to or cuts into its brush (Extrude Out, Push In in the polygon decal's inspector)
- Polygon decals: a component of their own (Polygon Decal), a region of one surface of any outline that doesn't cross itself, with a surface's material and that surface's texture coordinates
- The Polygon Decal tool shows the material a drawn decal gets, the active material or with Match Surface the surface's own; a click opens the Surface Browser on it
- The placement tool shows the material a new brush gets
- An opaque decal on a long hotspot mapped wall leaves the wall's panels far from it as they were
- The paint tool is only in the scene view's tools, no longer in the Tools menu

## 0.9.2-preview
- Chisel uses Unity's grid instead of drawing its own: it moves and rotates Unity's grid to where it snaps
- Chisel snaps at the grid size, rotation and scale steps of Unity's snap settings, also after a domain reload
- Removed the Chisel Snap Values overlay: its steps are the ones in Unity's snap settings
- ChiselContentsVolume.ContentsAt tells what contents a point is in (water, Solid, nothing), as the CSG decides it; it is kept with the model's meshes, so a player can ask too
- With the GPU Resident Drawer on, a brush no longer vanishes when an edit changes how many triangles its material's mesh has
- A corner snapped onto a corner a hair away moves alike in every brush that has it, so no crack opens between brushes

## 0.9.1-preview
- Chisel installs from its own git URL, https://github.com/RadicalCSG/com.chisel.git: it adds Custom Asset Metadata by itself when it's missing, and the rest of Chisel compiles once it's there
- Removed the Chisel Installer and its URL (?path=/Installer~)
- A model saved in a prefab keeps its generated meshes in the prefab: instances draw them without overrides, an instance whose geometry is overridden builds its own, and the prefab only keeps the meshes it uses
- Chisel's generated objects can be made in prefab mode
- The editor's helper meshes for hidden brushes and picking aren't saved with the model anymore
- Corners a hair apart are only snapped together along open outline edges, where a crack shows, and alike in every surface of a brush
- The paint tool and the operation buttons show their icons after a new install

## 0.9.0-preview
- What decals and hotspot sections cut into the drawn meshes without changing how they look is taken out again
- Normals are smoothed by smoothing group and by the model's smoothing angle without seams, however a surface is cut by other brushes, decals, paint or hotspot sections
- The sphere, capsule and torus have a smoothing group, like the cylinder
- A sphere's texture runs on from one face to the next
- A surface's paint grid grows with the surface
- Every project gets a brush contents list and paint settings
- Dragging in the hotspot layout window can be undone
- The paint brush settings are kept across domain reloads
- Entering play mode without a domain reload gives the same output
- Fixed player builds and the paint tool's color picker
- Fixed live paint, paint after a rebuild, and decal surfaces
- Fixed memory leaks: brush meshes, brush ids and wireframes are freed when nothing uses them or a scene closes
- The URP materials are on material version 11
- Requires the Unity 6.6 versions of Burst, Entities, Collections and Mathematics
- Custom Asset Metadata is a package of its own instead of a git submodule inside Chisel; the Chisel Installer installs both
- Cracks between surfaces of neighbouring brushes are closed: corners a hair apart become one, and an outline edge is split where another surface's corner lies on it
- A collider is only split where another collider has a corner
- Where two brushes of different contents have a face in the same place, the later brush's face is drawn
- A brush's contents can be changed with its Surfaces foldout open
- Clicking a generated mesh in the scene view picks the brush, not the generated object
- The tools show their icons after a new install
- An extruded shape's outline and path points can be edited again
- Changing a model's settings no longer makes Unity warn about SendMessage
- Removed the debug windows and menus that were for working on Chisel itself

## 0.4.0-preview
- Requires Unity 6.6 and the Universal Render Pipeline
