using UnityEditor;
using UnityEngine;
using Chisel.Core;
using Snapping = Chisel.Editors.Snapping;

namespace Chisel.Editors
{
    public enum ExtrusionState
    {
        None,
        Cancel,
        Commit,
        Modified
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ExtrusionHandle
    {
        internal readonly static int kHeightSizingHash = "HeightSizingHash".GetHashCode();
        public static ExtrusionState DoHandle(ref Vector3 position, Axis axis, float? snappingSteps = null)
        {
            var id = GUIUtility.GetControlID(kHeightSizingHash, FocusType.Keyboard);
            return ExtrusionHandle.Do(id, ref position, axis, snappingSteps);
        }

        static Vector3 s_StartPosition;
        static Vector2 s_StartMousePosition;
        static Vector2 s_CurrentMousePosition;
        // pressed while the height was drawn: only that press's release finishes it, not the release of the click that
        // finished the base
        static bool    s_Pressed;
        static Snapping1D s_Snapping1D = new Snapping1D();
            
        
        static void TakeControl(int id)
        {
            GUIUtility.hotControl = id;
            GUIUtility.keyboardControl = id;
            s_Pressed = false;
            EditorGUIUtility.SetWantsMouseJumping(1);
        }

        static void Finish(Event evt)
        {
            GUIUtility.hotControl = 0;
            GUIUtility.keyboardControl = 0;
            evt.Use();
            
            EditorGUIUtility.SetWantsMouseJumping(0);
        }

        static ExtrusionState Cancel(Event evt)
        {
            Finish(evt);
            return ExtrusionState.Cancel;
        }

        static ExtrusionState Commit(Event evt)
        {
            Finish(evt);
            return ExtrusionState.Commit;
        }
            
        public static ExtrusionState Do(int id, ref Vector3 position, Axis axis, float? snappingSteps = null)
        {
            if (!snappingSteps.HasValue)
                snappingSteps = Snapping.MoveSnappingSteps[(int)axis];
            return Do(id, ref position, axis, snappingSteps.Value);
        }

        static ExtrusionState Do(int id, ref Vector3 position, Axis axis, float snappingSteps)
        {
            var transformation  = UnityEditor.Handles.matrix;
            var state           = ExtrusionState.None;
            var evt             = Event.current;
            var type            = evt.GetTypeForControl(id);
            switch (type)
            {
                case EventType.ValidateCommand: { if (evt.commandName == PointDrawing.kSoftDeleteCommand) { evt.Use(); break; } break; }
                case EventType.ExecuteCommand:	{ if (evt.commandName == PointDrawing.kSoftDeleteCommand) { state = Cancel(evt); break; } break; }
                case EventType.KeyDown:			{ if (evt.keyCode == PointDrawing.kCancelKey || 
                                                      PointDrawing.IsCommitKey(evt)) { evt.Use(); break; } break; }
                case EventType.KeyUp:			{ if (evt.keyCode == PointDrawing.kCancelKey) { state = Cancel(evt); break; } else
                                                  if (PointDrawing.IsCommitKey(evt)) { state = Commit(evt); break; } break; }
                    
                case EventType.MouseDrag:
                case EventType.MouseMove:
                {
                    // If we can, make current control hot
                    if (GUIUtility.hotControl == 0)
                    {
                        TakeControl(id);
                        s_StartPosition = transformation.MultiplyPoint(position); 
                        s_StartMousePosition = evt.mousePosition - evt.delta;
                        s_CurrentMousePosition = s_StartMousePosition;
                        s_Snapping1D.Initialize(evt.mousePosition,
                                                s_StartPosition, 
                                                ((Vector3)transformation.GetColumn((int)axis)).normalized,
                                                snappingSteps);
                    }

                    // If another control is hot, don't do anything
                    if (GUIUtility.hotControl != id)
                        break;
                        
                    // necessary to get accurate mouse cursor position when wrapping around screen due to using EditorGUIUtility.SetWantsMouseJumping
                    s_CurrentMousePosition += evt.delta;
                    SceneView.RepaintAll();

                    // the grid size can change while the handle is held, so snap at the step of the moment
                    s_Snapping1D.SnappingStep = snappingSteps;

                    if (!s_Snapping1D.Move(s_CurrentMousePosition))
                        break;

                    position = transformation.inverse.MultiplyPoint(SnappingUtility.Quantize(s_Snapping1D.WorldSnappedPosition));
                    state = ExtrusionState.Modified;
                    evt.Use(); 
                    break; 
                }
                case EventType.Layout:
                {
                    UnityEditor.HandleUtility.AddControl(id, 0.0f);
                    break;
                }
                case EventType.MouseDown:
                {
                    if (GUIUtility.hotControl != id)
                        break;

                    s_Pressed = evt.button == 0;
                    evt.Use();
                    break;
                }
                case EventType.MouseUp:
                {
                    if (GUIUtility.hotControl != id || evt.button != 0)
                        break;
                    if (!s_Pressed)
                    {
                        evt.Use();
                        break;
                    }

                    state = Commit(evt);
                    evt.Use();
                    break;
                }
            }
            return state;
        }
    }
}
