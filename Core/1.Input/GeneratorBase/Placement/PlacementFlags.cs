using System;

namespace Chisel.Core
{
    [Flags]
    public enum PlacementFlags
    {
        [ToggleFlag("size_from_bottom",   "From The Bottom: its height goes one way from where it is drawn. Click to let it go both ways",
                    "size_from_center",   "From The Center: its height goes both ways from where it is drawn. Click to let it go one way")]
        GenerateFromCenterY     = 1,

        
        [ToggleFlag("drag_to_height",     "Dragged Height: drag out its height after its base is drawn. Click to let the base set it",
                    "auto_height",       "Height From The Base: as high as the shorter side of its base. Click to drag it out instead")]
        HeightEqualsXZ          = 2,

        
        [ToggleFlag("drag_to_height",     "Dragged Height: drag out its height after its base is drawn. Click to let the base set it",
                    "auto_height",       "Height From The Base: half as high as the shorter side of its base. Click to drag it out instead")]
        HeightEqualsHalfXZ      = 4,

        
        [ToggleFlag("rectangular_base",  "Free Base: its width and its depth are each as drawn. Click to keep them the same",
                    "square_base",       "Square Base: as wide as it is deep. Click to draw its width and its depth each as you like")]
        SameLengthXZ            = 8,


        [ToggleFlag("size_base_from_corner", "From A Corner: its base is drawn from one corner to the opposite one. Click to draw it from its center",
                    "size_base_from_center", "From Its Center: its base is drawn from its center outwards. Click to draw it from a corner")]
        GenerateFromCenterXZ    = 16,

        [ToggleFlag(ignore: true)] None = 0,
        [ToggleFlag(ignore: true)] AlwaysFaceUp         = 32,
        [ToggleFlag(ignore: true)] AlwaysFaceCameraXZ   = 64,
    }
}
