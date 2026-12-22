using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    public static class ChiselPlacementTurn
    {
        // drawn wider than deep, a generator that runs along its depth is turned a quarter round up, to run along the long
        // side: its frame turned, and the drawn box in it. Turned, its width or depth can come out negative; the frame already
        // says which way it runs, so those are kept positive. Its height keeps its sign: negative, it is drawn down
        public static void AlongLongSide(ref Matrix4x4 transformation, ref Bounds bounds)
        {
            if (Mathf.Abs(bounds.size.x) <= Mathf.Abs(bounds.size.z))
                return;
            var turn = Quaternion.AngleAxis(90, Vector3.up);
            transformation = transformation * Matrix4x4.Rotate(turn);
            var back = Quaternion.Inverse(turn);
            var size = back * bounds.size;
            bounds = new Bounds(back * bounds.center, new Vector3(Mathf.Abs(size.x), bounds.size.y, Mathf.Abs(size.z)));
        }

        // A generator that starts at the front of its frame (z) and runs to the back is turned half round up, to start where
        // its depth was drawn to: at the corner across from where the base was started (drawn: from that corner to this one,
        // in the space the frame is in). With nothing drawn along its depth, as when that is pulled out of a wall, it is
        // turned too
        public static void TheWayDrawn(ref Matrix4x4 transformation, ref Bounds bounds, Vector3 drawn)
        {
            const float kNothingDrawn = 1e-4f;
            if (Vector3.Dot(transformation.GetColumn(2), drawn) >= kNothingDrawn)
                return;
            // written out, so the frame's axes stay exact
            transformation = transformation * Matrix4x4.Scale(new Vector3(-1, 1, -1));
            var center = bounds.center;
            bounds.center = new Vector3(-center.x, center.y, -center.z);
        }

        // The turn that puts the active grid on a surface: its up on the surface's normal, its x along the grid's x as seen
        // on the surface (its z, when its x is along the normal), so what is drawn runs the grid's way on every surface. On a
        // surface that faces the way the grid does it is the grid itself
        public static Quaternion SurfaceTurn(Vector3 gridUp, Vector3 gridRight, Vector3 surfaceNormal)
        {
            const float kAlongNormal = 1e-6f;
            var normal      = surfaceNormal.normalized;
            var gridForward = Vector3.Cross(gridRight, gridUp);
            var right       = Vector3.ProjectOnPlane(gridRight, normal);
            if (right.sqrMagnitude < kAlongNormal)
                right = Vector3.ProjectOnPlane(gridForward, normal);
            var forward = Vector3.Cross(right.normalized, normal);
            return Quaternion.LookRotation(forward, normal) * Quaternion.Inverse(Quaternion.LookRotation(gridForward, gridUp));
        }

        // A generator that always stands up: its frame turned so its y is the axis of the frame closest to up, that
        // axis's own way round, with a turn, never a mirror. The drawn box, and the way it was drawn out of the surface
        // (extrusion, in the frame), are turned with it; each size stays as drawn, only along the axis it is now on
        public static void FaceUp(ref Matrix4x4 transformation, ref Bounds bounds, ref Vector3 extrusion, Vector3 up)
        {
            var dots = new Vector3(Vector3.Dot(transformation.GetColumn(0), up),
                                   Vector3.Dot(transformation.GetColumn(1), up),
                                   Vector3.Dot(transformation.GetColumn(2), up));
            var abs  = new Vector3(Mathf.Abs(dots.x), Mathf.Abs(dots.y), Mathf.Abs(dots.z));
            // the frame's new axes, in the frame: x = y cross z, so it stays a turn
            Vector3 newX, newY, newZ;
            if (abs.y >= abs.x && abs.y >= abs.z)
            {
                if (dots.y >= 0)
                    return;
                newX = Vector3.right; newY = Vector3.down; newZ = Vector3.back;
            } else if (abs.x >= abs.z)
            {
                var sign = dots.x < 0 ? -1.0f : 1.0f;
                newY = Vector3.right * sign; newZ = Vector3.forward; newX = Vector3.down * sign;
            } else
            {
                var sign = dots.z < 0 ? -1.0f : 1.0f;
                newY = Vector3.forward * sign; newX = Vector3.right; newZ = Vector3.down * sign;
            }
            var turn = new Matrix4x4(newX, newY, newZ, new Vector4(0, 0, 0, 1));
            transformation = transformation * turn;
            var back = turn.transpose;
            var size = bounds.size;
            bounds = new Bounds(back.MultiplyVector(bounds.center),
                                new Vector3(Vector3.Dot(Abs(newX), size), Vector3.Dot(Abs(newY), size), Vector3.Dot(Abs(newZ), size)));
            extrusion = back.MultiplyVector(extrusion);
        }

        // The drawn box, height long along extrusion from the frame's middle: the frame moved to the middle of the box's
        // bottom (y is up), the box above it. Drawn on a floor that is where the frame already was
        public static void FromBottomMiddle(ref Matrix4x4 transformation, ref Bounds bounds, Vector3 extrusion, float height)
        {
            var middle = extrusion * (height * 0.5f);
            var bottom = new Vector3(middle.x, middle.y - bounds.size.y * 0.5f, middle.z);
            transformation = transformation * Matrix4x4.Translate(bottom);
            bounds.center = middle - bottom;
        }

        // A generator that only goes up: a box drawn down from the frame, with the frame moved to its bottom
        public static void Upwards(ref Matrix4x4 transformation, ref Bounds bounds)
        {
            var size = bounds.size;
            if (size.y >= 0)
                return;
            transformation = transformation * Matrix4x4.Translate(new Vector3(0, size.y, 0));
            bounds = new Bounds(bounds.center - new Vector3(0, size.y, 0), new Vector3(size.x, -size.y, size.z));
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }

    public enum GeneratorModeState
    {
        None,

        Commit,
        Cancel,
        
        Update
    }

    public class ChiselShapePlacementToolInstance<PlacementToolDefinitionType, DefinitionType, Generator> : ChiselPlacementToolInstanceWithDefinition<PlacementToolDefinitionType, DefinitionType, Generator>
        // PlacementToolDefinition needs to be a ScriptableObject so we can create an Editor for it
        where PlacementToolDefinitionType : ChiselShapePlacementTool<DefinitionType>
        // We need the DefinitionType to be able to strongly type the Generator
        where DefinitionType    : IChiselNodeGenerator, new()
        where Generator         : ChiselNodeGeneratorComponent<DefinitionType>
    {
        public ChiselShapePlacementToolInstance(string toolName, string group)
        {
            internalToolName = toolName;
            internalGroup = group;
            shownHandles = new ChiselLockedHandles(handles);
        }

        readonly string internalToolName;
        readonly string internalGroup;

        public override string ToolName => internalToolName;
        public override string Group    => internalGroup;

        readonly ChiselEditorHandles handles = new();
        // what is placed only shows: there is nothing to drag until it's made
        readonly ChiselLockedHandles shownHandles;

        /// <summary>The generator made of the shape drawn (its center moved to the origin), height high, in the model
        /// beneath it (else the active one); null where none can be added. Drawn on a Chisel surface (surfaceBeneath), it
        /// takes its material and UV scale (ChiselMatchSurface).</summary>
        internal ChiselNodeGeneratorComponent<DefinitionType> Create(Matrix4x4 transformation, Curve2D shape, float height, ChiselModelComponent modelBeneathCursor,
                                                                     ChiselSurface surfaceBeneath = null)
        {
            this.surfaceBeneath = surfaceBeneath;
            var center2D = shape.Center;
            var center3D = new Vector3(center2D.x, 0, center2D.y);
            var parentTransform = ParentFor(modelBeneathCursor);
            generatedComponent = ChiselComponentFactory.Create(generatorType, ToolName, parentTransform,
                                                                  transformation * Matrix4x4.TRS(center3D, Quaternion.identity, Vector3.one))
                                as ChiselNodeGeneratorComponent<DefinitionType>;
            if (!generatedComponent)
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.AddLockReason(parentTransform));
                return null;
            }
            shape.Center = Vector2.zero;
            generatedComponent.definition.Reset();
            generatedComponent.SurfaceDefinition?.Reset();
            generatedComponent.Operation = forceOperation ?? DrawnOperation(height, modelBeneathCursor);
            PlacementToolDefinition.OnCreate(ref generatedComponent.definition, shape);
            PlacementToolDefinition.OnUpdate(ref generatedComponent.definition, height);
            generatedComponent.OnValidate();
            ChiselMatchSurface.ApplyTo(generatedComponent, surfaceBeneath);
            generatedComponent.ResetTreeNodes();
            return generatedComponent;
        }

        public override void OnSceneGUI(SceneView sceneView, Rect dragArea)
        {
            switch (ShapeExtrusionHandle.Do(dragArea, out Curve2D shape, out float height, out ChiselModelComponent modelBeneathCursor, out Matrix4x4 transformation, Axis.Y))
            {
                case ShapeExtrusionState.Modified:
                case ShapeExtrusionState.Create:
                {
                    // the shape doesn't change while its height is drawn: while the rest stays the same, it was made of
                    // it already
                    var input = new PreviewKey
                    {
                        height             = height,
                        transformation     = transformation,
                        modelBeneathCursor = modelBeneathCursor,
                        forceOperation     = forceOperation
                    };
                    if (!PreviewChanged(input) && generatedComponent)
                        break;

                    // flatter than a generator can be there is no shape: it is hidden until it has a height again, and
                    // finishing then makes nothing
                    var flat = Mathf.Abs(height) < ChiselGeneratorLimits.kMinSize;
                    if (!generatedComponent)
                    {
                        if (!flat)
                            Create(transformation, shape, height, modelBeneathCursor, PointDrawing.SurfaceBeneath);
                    } else
                    {
                        if (generatedComponent.gameObject.activeSelf == flat)
                            generatedComponent.gameObject.SetActive(!flat);
                        if (flat)
                            break;
                        generatedComponent.Operation = forceOperation ?? DrawnOperation(height, modelBeneathCursor);
                        PlacementToolDefinition.OnUpdate(ref generatedComponent.definition, height);
                        generatedComponent.OnValidate();
                        ChiselMatchSurface.ApplyTo(generatedComponent, surfaceBeneath);
                        generatedComponent.ClearHashes();
                    }
                    break;
                }
                
                case ShapeExtrusionState.Commit:        { if (generatedComponent && generatedComponent.gameObject.activeSelf) Commit(generatedComponent, PlacementToolDefinition.CreateAsBrush); else Cancel(); break; }
                case ShapeExtrusionState.Cancel:        { Cancel(); break; }
            }

            if (ChiselOutlineRenderer.VisualizationMode != VisualizationMode.SimpleOutline)
                ChiselOutlineRenderer.VisualizationMode = VisualizationMode.SimpleOutline;

            var temp = Handles.matrix;
            Handles.matrix *= transformation;
            handles.Start(null, sceneView);
            // measurements in front of the lines, as while it's edited
            Measurements.BeginLabels();
            try { PlacementToolDefinition.OnPaint(shownHandles, shape, height); }
            finally
            {
                Measurements.EndLabels();
                handles.End();
                Handles.matrix = temp;
            }
        }
    }
    
    public class ChiselBoundsPlacementToolInstance<PlacementToolDefinitionType, DefinitionType, Generator> 
        : ChiselPlacementToolInstanceWithDefinition<PlacementToolDefinitionType, DefinitionType, Generator>
        // PlacementToolDefinition needs to be a ScriptableObject so we can create an Editor for it
        where PlacementToolDefinitionType : ChiselBoundsPlacementTool<DefinitionType>
        // We need the DefinitionType to be able to strongly type the Generator
        where DefinitionType    : IChiselNodeGenerator, new()
        where Generator         : ChiselNodeGeneratorComponent<DefinitionType>
    {
        public ChiselBoundsPlacementToolInstance(string toolName, string group)
        {
            internalToolName = toolName;
            internalGroup = group;
            shownHandles = new ChiselLockedHandles(handles);
        }

        readonly string internalToolName;
        readonly string internalGroup;

        public override string ToolName => internalToolName;
        public override string Group => internalGroup;

        Vector3 componentPosition   = Vector3.zero;
        Vector3 upAxis              = Vector3.zero;

        readonly ChiselEditorHandles handles = new();
        // what is placed only shows: there is nothing to drag until it's made
        readonly ChiselLockedHandles shownHandles;

        // Drawn from its middle, a generator built upwards is moved down by half its height; one built around its
        // origin is moved up by half, unless drawn from its middle
        void Lift(PlacementFlags flags, float height)
        {
            var lift = (PlacementToolDefinition.CenteredOnY ? 0.5f : 0.0f) -
                       (((flags & PlacementFlags.GenerateFromCenterY) == PlacementFlags.GenerateFromCenterY) ? 0.5f : 0.0f);
            if (lift != 0)
                generatedComponent.transform.localPosition = componentPosition + (upAxis * (height * lift));
        }


        /// <summary>Turns and moves the frame of the box drawn, and the box in it, to the way the generator is built. The box
        /// stays where it is. drawn goes from where its base was started to its other corner</summary>
        internal void FitToGenerator(ref Matrix4x4 transformation, ref Bounds bounds, Vector3 drawn)
        {
            if (PlacementToolDefinition.AlongLongSide)
                ChiselPlacementTurn.AlongLongSide(ref transformation, ref bounds);
            if (PlacementToolDefinition.TheWayDrawn)
                ChiselPlacementTurn.TheWayDrawn(ref transformation, ref bounds, drawn);
            if (PlacementToolDefinition.UpwardsOnly)
                ChiselPlacementTurn.Upwards(ref transformation, ref bounds);
        }

        /// <summary>The generator made in the box drawn so far, in the model beneath it (else the active one): pulled out of
        /// or pushed into the surface as the height says, as when it is dragged (a box placed again is made and finished
        /// at once). Drawn on a Chisel surface (surfaceBeneath), it takes its material and UV scale (ChiselMatchSurface).</summary>
        internal ChiselNodeGeneratorComponent<DefinitionType> Create(Matrix4x4 transformation, Bounds bounds, float height, ChiselModelComponent modelBeneathCursor, PlacementFlags flags,
                                                                     ChiselSurface surfaceBeneath = null)
        {
            this.surfaceBeneath = surfaceBeneath;
            var parentTransform = ParentFor(modelBeneathCursor);
            generatedComponent  = ChiselComponentFactory.Create(generatorType, ToolName, parentTransform, transformation)
                                as ChiselNodeGeneratorComponent<DefinitionType>;
            if (!generatedComponent)
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.AddLockReason(parentTransform));
                return null;
            }
            componentPosition   = generatedComponent.transform.localPosition;
            upAxis              = generatedComponent.transform.up;

            generatedComponent.surfaceArray?.Reset();
            generatedComponent.Operation = forceOperation ?? DrawnOperation(height, modelBeneathCursor);
            PlacementToolDefinition.Place(ref generatedComponent.definition, bounds);
            generatedComponent.OnValidate();
            ChiselMatchSurface.ApplyTo(generatedComponent, surfaceBeneath);

            Lift(flags, height);
            generatedComponent.ResetTreeNodes();
            return generatedComponent;
        }

        // The generator being drawn as it is made of what is drawn (Place), validated unless it is flat; shown while it's
        // drawn, also when it is too flat to be made. Cached from one drawing to the next, so what is cached of how it's drawn
        // is used again
        DefinitionType drawnDefinition;
        bool           hasDrawnDefinition;

        /// <summary>The generator being drawn as OnPaint gets it; default before anything is drawn</summary>
        internal DefinitionType DrawnDefinition => hasDrawnDefinition ? drawnDefinition : default;

        public override void Reset()
        {
            base.Reset();
            hasDrawnDefinition = false;
        }

        /// <summary>The box drawn is bounds in the frame transformation, height high, over modelBeneathCursor: the generator
        /// being drawn is made of it with the tool's options, or changed to it. While they all stay the same nothing is
        /// done: it was made of them already. Thinner than the tool's MinimumSize along an axis it can't be made: it is hidden
        /// until it has a size again, and finishing then makes nothing</summary>
        internal void Draw(Matrix4x4 transformation, Bounds bounds, float height, ChiselModelComponent modelBeneathCursor, PlacementFlags flags)
        {
            var input = new PreviewKey
            {
                bounds             = bounds,
                height             = height,
                transformation     = transformation,
                modelBeneathCursor = modelBeneathCursor,
                forceOperation     = forceOperation
            };
            if (!PreviewChanged(input) && hasDrawnDefinition)
                return;

            var tool = PlacementToolDefinition;
            if (drawnDefinition == null)
                drawnDefinition = new DefinitionType();
            tool.PlacePreview(ref drawnDefinition, bounds);
            hasDrawnDefinition = true;

            var flat = tool.IsFlat(bounds);

            if (!generatedComponent)
            {
                if (!flat)
                    Create(transformation, bounds, height, modelBeneathCursor, flags, PointDrawing.SurfaceBeneath);
                return;
            }

            if (generatedComponent.gameObject.activeSelf == flat)
                generatedComponent.gameObject.SetActive(!flat);
            if (flat)
                return;

            ChiselComponentFactory.SetTransform(generatedComponent, transformation);
            componentPosition = generatedComponent.transform.localPosition;
            generatedComponent.Operation = forceOperation ?? DrawnOperation(height, modelBeneathCursor);
            tool.Place(ref generatedComponent.definition, bounds);
            generatedComponent.OnValidate();
            ChiselMatchSurface.ApplyTo(generatedComponent, surfaceBeneath);

            Lift(flags, height);

            generatedComponent.ClearHashes();
        }

        public override void OnSceneGUI(SceneView sceneView, Rect dragArea)
        {
            var generatoreModeFlags = PlacementToolDefinition.PlacementFlags;

            if ((generatoreModeFlags & (PlacementFlags.HeightEqualsHalfXZ | PlacementFlags.HeightEqualsXZ)) != 0)
                generatoreModeFlags |= PlacementFlags.SameLengthXZ;

            var state = RectangleExtrusionHandle.Do(dragArea, out Bounds bounds, out float height, out ChiselModelComponent modelBeneathCursor, out Matrix4x4 transformation, out Vector3 drawn, generatoreModeFlags, Axis.Y,
                                                    shift: Event.current.shift, control: EditorGUI.actionKey,
                                                    heightOfLongestSide: PlacementToolDefinition.HeightOfLongestSide,
                                                    minimumSize: PlacementToolDefinition.MinimumSize);
            FitToGenerator(ref transformation, ref bounds, drawn);

            switch (state)
            {
                case GeneratorModeState.Update:     { Draw(transformation, bounds, height, modelBeneathCursor, generatoreModeFlags); break; }
                case GeneratorModeState.Commit:     { if (generatedComponent && generatedComponent.gameObject.activeSelf) { Commit(generatedComponent, PlacementToolDefinition.CreateAsBrush); } else Cancel(); break; }
                case GeneratorModeState.Cancel:     { Cancel(); break; }
            }

            if (ChiselOutlineRenderer.VisualizationMode != VisualizationMode.SimpleOutline)
                ChiselOutlineRenderer.VisualizationMode = VisualizationMode.SimpleOutline;

            var temp = Handles.matrix;
            Handles.matrix = transformation;
            handles.Start(null, sceneView);
            // measurements in front of the lines, as while it's edited
            Measurements.BeginLabels();
            try { PlacementToolDefinition.OnPaint(shownHandles, bounds, DrawnDefinition); }
            finally
            {
                Measurements.EndLabels();
                handles.End();
                Handles.matrix = temp;
            }
        }
    }



    public abstract class ChiselGeneratorDefinitionEditor<ComponentType, DefinitionType> 
        : ChiselGeneratorEditor<ComponentType>
        where ComponentType  : ChiselNodeGeneratorComponent<DefinitionType>
        where DefinitionType : IChiselNodeGenerator, new()
    {
        protected override void OnScene(IChiselHandles handles, ComponentType generator)
        {
            Measurements.BeginLabels();
            try
            {
                if (handles is ChiselEditorHandles editorHandles)
                {
                    editorHandles.EditDefinition(generator);
                    editorHandles.DoDefaultMoveGizmo();
                } else
                    generator.definition.OnEdit(handles);
            }
            finally { Measurements.EndLabels(); }
        }

        // a locked generator's measurements, as labels
        protected override void OnLockedScene(IChiselHandles lockedHandles, ComponentType generator)
        {
            Measurements.BeginLabels();
            try { generator.definition.OnEdit(lockedHandles); }
            finally { Measurements.EndLabels(); }
        }

        // the settings marked [SceneHandle] where they are declared; cached, as the settings shown ask on every repaint
        internal sealed override bool HasHandle(string setting)
        {
            if (!m_HasHandle.TryGetValue(setting, out var hasHandle))
                m_HasHandle[setting] = hasHandle = SceneHandleAttribute.IsDefined(kSettingsType, setting);
            return hasHandle;
        }

        static readonly System.Type kSettingsType = typeof(DefinitionType).GetField(nameof(ChiselBoxDefinition.settings))?.FieldType;
        readonly System.Collections.Generic.Dictionary<string, bool> m_HasHandle = new();
    }
}
