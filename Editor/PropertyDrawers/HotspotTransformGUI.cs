using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A surface's texture placement, as the surface options and the brush inspector show it: for a hotspot material its
    // HotspotSurface in the rows a planar mapping has (translation, scale, rotation) and the tile it keeps
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class HotspotTransformGUI
    {
        const float kSpacing = 2;
        const float kTurnWidth = 30;

        static readonly GUIContent kTranslationContents = new("Translation", "How far a repeating tile's repeats move along the texture's right and up, in repeats");
        static readonly GUIContent kScaleContents       = new("Scale", "How many of the tile's pixels a unit of the surface takes, as the tile's pixels per unit times this: 2 draws the texture half as large. A negative U mirrors it left to right, a negative V top to bottom");
        static readonly GUIContent kRotationContents    = new("Rotation", "Degrees the texture turns around the surface's normal, clockwise as the surface is seen");
        static readonly GUIContent kTileContents        = new("Hotspot Tile", "The tile of the material's hotspot layout this surface keeps; Automatic lets matching choose");
        static readonly GUIContent kPreviousContents    = new("<", "The previous variation: another of the tiles that fit this surface equally well, or another of the material's variants");
        static readonly GUIContent kNextContents        = new(">", "The next variation: another of the tiles that fit this surface equally well, or another of the material's variants");
        const float kStepWidth = 22;

        public static ChiselHotspotLayout LayoutOf(Material material)
        {
            if (material == null)
                return null;
            var metadata = material.GetMetadataOfType<ChiselSurfaceMetadata>();
            return metadata != null ? metadata.hotspotLayout : null;
        }

        // the rows of OnGUI, and the one of TileGUI
        public static float Height => 3 * EditorGUIUtility.singleLineHeight + 2 * kSpacing;
        public static float TileHeight => EditorGUIUtility.singleLineHeight;

        // the steps beside the rotation field, counter-clockwise ones first; positive turns clockwise seen from in front
        internal static readonly float[] kTurns = { -90, -45, -15, 15, 45, 90 };
        internal static readonly GUIContent[] kTurnContents =
        {
            new("-90", "A quarter turn counter-clockwise"),
            new("-45", "Turn 45 degrees counter-clockwise"),
            new("-15", "Turn 15 degrees counter-clockwise"),
            new("+15", "Turn 15 degrees clockwise"),
            new("+45", "Turn 45 degrees clockwise"),
            new("+90", "A quarter turn clockwise"),
        };
        internal const float kMinRotationFieldWidth = 40;

        // the steps shown as the row narrows: all of them, then without the 45 degree ones, then only the 15 degree ones,
        // then none
        static readonly int[][] kTurnsByRoom = { new[] { 0, 1, 2, 3, 4, 5 }, new[] { 0, 2, 3, 5 }, new[] { 2, 3 }, new int[0] };

        // The most steps that fit at their width beside the field
        internal static int[] TurnsShown(Rect position)
        {
            foreach (var turns in kTurnsByRoom)
            {
                if (position.width >= kMinRotationFieldWidth + turns.Length * kTurnWidth)
                    return turns;
            }
            return kTurnsByRoom[^1];
        }

        // the angle a step leaves, kept within 0 to 360
        internal static float Turned(float rotation, float turn) => Mathf.Repeat(rotation + turn, 360);

        // A hotspot mapped surface's rotation, which is stored counter-clockwise, as it is shown: clockwise, as a planar
        // mapping's. The rotate tool leaves one from 0 to 360, shown the short way round
        internal static float ShownRotation(float stored)
        {
            var shown = 0 - stored;
            return shown <= -180 ? shown + 360 : shown;
        }

        // A shown rotation of a hotspot mapped surface as it is stored
        internal static float StoredRotation(float shown) => 0 - shown;

        internal static Rect RotationFieldRect(Rect position)
        {
            var count = TurnsShown(position).Length;
            return new Rect(position.x, position.y, position.width - count * kTurnWidth, position.height);
        }

        // where the slot'th button shown is
        internal static Rect TurnButtonRect(Rect position, int slot)
        {
            var count = TurnsShown(position).Length;
            return new Rect(position.xMax - (count - slot) * kTurnWidth, position.y, kTurnWidth, position.height);
        }

        // A rotation field with as many steps beside it as there's room for
        internal static float RotationField(Rect position, float rotation)
        {
            var fieldRect = RotationFieldRect(position);
            rotation = EditorGUI.FloatField(fieldRect, GUIContent.none, rotation);
            ChiselValueFieldGUI.DrawSuffix(fieldRect, ChiselValueKind.Angle);
            var shown = TurnsShown(position);
            var last = shown.Length - 1;
            for (int slot = 0; slot <= last; slot++)
            {
                var style = slot == 0 ? EditorStyles.miniButtonLeft : slot == last ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                var turn = shown[slot];
                if (GUI.Button(TurnButtonRect(position, slot), kTurnContents[turn], style))
                {
                    GUI.changed = true;
                    rotation = Turned(rotation, kTurns[turn]);
                }
            }
            return rotation;
        }

        static Rect Row(ref Rect position, GUIContent label, bool hasLabel)
        {
            var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            position.y += row.height + kSpacing;
            var id = GUIUtility.GetControlID(FocusType.Keyboard);
            var prevIndent = EditorGUI.indentLevel;
            var field = EditorGUI.PrefixLabel(row, id, hasLabel ? label : GUIContent.none);
            EditorGUI.indentLevel = prevIndent;
            return field;
        }

        // How the tile lies on the surface: translation, scale and rotation
        internal static void OnGUI(Rect position, SerializedProperty hotspotProp, bool hasLabel = true)
        {
            var offsetX  = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.offset) + ".x");
            var offsetY  = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.offset) + ".y");
            var density  = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.density));
            var mirror   = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.mirror));
            var mirrorY  = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.mirrorY));
            var rotation = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.rotation));

            var prevMixed  = EditorGUI.showMixedValue;
            var prevIndent = EditorGUI.indentLevel;
            try
            {
                var field = Row(ref position, kTranslationContents, hasLabel);
                EditorGUI.indentLevel = 0;
                EditorGUI.showMixedValue = offsetX.hasMultipleDifferentValues || offsetY.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                var offset = UVMatrixPropertyDrawer.UVField(ChiselVectorFields.TwoOfThree(field), new Vector2(offsetX.floatValue, offsetY.floatValue));
                if (EditorGUI.EndChangeCheck())
                {
                    offsetX.floatValue = offset.x;
                    offsetY.floatValue = offset.y;
                }
                EditorGUI.indentLevel = prevIndent;

                // one density, its signs the mirrors
                field = Row(ref position, kScaleContents, hasLabel);
                EditorGUI.indentLevel = 0;
                var size = density.floatValue > 0 ? density.floatValue : 1;
                var scale = new Vector2(mirror.boolValue ? -size : size, mirrorY.boolValue ? -size : size);
                EditorGUI.showMixedValue = density.hasMultipleDifferentValues || mirror.hasMultipleDifferentValues || mirrorY.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                var newScale = UVMatrixPropertyDrawer.UVField(ChiselVectorFields.TwoOfThree(field), scale);
                if (EditorGUI.EndChangeCheck())
                {
                    var magnitude = Mathf.Abs(newScale.x) != size ? Mathf.Abs(newScale.x) : Mathf.Abs(newScale.y);
                    density.floatValue = Mathf.Clamp(magnitude, 1.0f / 64, 64);
                    mirror.boolValue   = newScale.x < 0;
                    mirrorY.boolValue  = newScale.y < 0;
                }
                EditorGUI.indentLevel = prevIndent;

                field = Row(ref position, kRotationContents, hasLabel);
                EditorGUI.indentLevel = 0;
                EditorGUI.showMixedValue = rotation.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                var newRotation = RotationField(field, ShownRotation(rotation.floatValue));
                if (EditorGUI.EndChangeCheck())
                    rotation.floatValue = StoredRotation(newRotation);
            }
            finally
            {
                EditorGUI.showMixedValue = prevMixed;
                EditorGUI.indentLevel = prevIndent;
            }
        }

        // The tile the surfaces keep, and the steps through their variations
        // variations: how many the surfaces have (ChiselHotspotGroupEdit.MostVariations); Next Variation is off at 1, and
        // for a pinned tile when it is not known (-1)
        // surfaces: the ones the tile is chosen for (HotspotTilePicker), asked again while the picker is open
        // descriptionIndex: the surface's, which the seed is hashed with (the variation the arrows step from)
        internal static void TileGUI(Rect position, SerializedProperty hotspotProp, bool hasLabel = true, int variations = -1,
                                     System.Func<IEnumerable<SurfaceReference>> surfaces = null, int descriptionIndex = 0)
        {
            var pinned = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.pinnedTile));
            var seed   = hotspotProp.FindPropertyRelative(nameof(HotspotSurface.seed));

            var prevIndent = EditorGUI.indentLevel;
            try
            {
                var field = Row(ref position, kTileContents, hasLabel);
                EditorGUI.indentLevel = 0;
                var previous = new Rect(field.xMax - 2 * kStepWidth, field.y, kStepWidth, field.height);
                var next     = new Rect(field.xMax - kStepWidth, field.y, kStepWidth, field.height);
                field.width -= 2 * kStepWidth + 2;
                using (new EditorGUI.DisabledScope(variations >= 0 ? variations <= 1 : (pinned.intValue != 0 || pinned.hasMultipleDifferentValues)))
                {
                    var step = 0;
                    if (GUI.Button(previous, kPreviousContents, EditorStyles.miniButtonLeft)) step = -1;
                    if (GUI.Button(next, kNextContents, EditorStyles.miniButtonRight))         step = 1;
                    if (step != 0)
                    {
                        seed.uintValue = StepSeed(seed.uintValue, descriptionIndex, variations, step);
                        GUI.changed = true;
                    }
                }
                // what each hotspot material's surfaces keep, most used first: "B2 / Automatic"
                var groups = surfaces != null ? HotspotTileChoice.GroupsOf(surfaces(), (_, _) => null) : null;
                var shown = new GUIContent(groups != null && groups.Count > 0 ? HotspotTileChoice.FieldText(groups) : HotspotTileChoice.kDash);
                using (new EditorGUI.DisabledScope(groups == null || groups.Count == 0))
                {
                    if (EditorGUI.DropdownButton(field, shown, FocusType.Keyboard))
                        HotspotTilePicker.Show(field, surfaces);
                }
            }
            finally
            {
                EditorGUI.indentLevel = prevIndent;
            }
        }

        internal static uint NextSeed(uint seed)     => seed * 1664525u + 1013904223u;
        internal static uint PreviousSeed(uint seed) => (seed - 1013904223u) * 4276115653u;

        // The variation a surface's seed picks, as matching does (HotspotMatcher.Pick, the job hashing the seed with the
        // surface's description index), of variations
        static uint VariationOf(uint seed, int descriptionIndex, int variations)
        {
            var hashed = HotspotSurface.MatchSeed(seed, descriptionIndex);
            return Unity.Mathematics.math.hash(new Unity.Mathematics.uint2(hashed, 0x9E3779B9u)) % (uint)variations;
        }

        // The seed of the next (step 1) or previous (-1) variation, so the arrows go through them in order; when the
        // number of variations is not known, just the next or previous seed
        internal static uint StepSeed(uint seed, int descriptionIndex, int variations, int step)
        {
            if (variations <= 1)
                return step > 0 ? NextSeed(seed) : PreviousSeed(seed);
            var target = (uint)((VariationOf(seed, descriptionIndex, variations) + variations + step) % variations);
            var start = seed;
            for (int i = 0; i < 1 << 16; i++)
            {
                seed = step > 0 ? NextSeed(seed) : PreviousSeed(seed);
                if (VariationOf(seed, descriptionIndex, variations) == target)
                    return seed;
            }
            return step > 0 ? NextSeed(start) : PreviousSeed(start);
        }
    }
}
