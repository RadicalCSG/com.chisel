using System.Collections.Generic;
using Unity.Collections;

namespace Chisel.Core
{
    public enum ShapeStep : byte
    {
        Outline,    // whether the place is in the outline, applied to what is there by its operation
        Begin,      // a group starts, with nothing
        End         // a group ends, and what it made is applied to what is there by its operation
    }

    public struct ShapeInstruction
    {
        public ShapeStep      step;
        public ShapeOperation operation;
        public int            outline;     // for an Outline step
    }

    // What a shape fills at a place, as a program run on a stack, as ChiselShapeOutline finds what is solid among brushes:
    // its outlines and groups in order, top to bottom as its hierarchy shows them, starting with nothing
    public static class ShapeProgram
    {
        public static bool Combine(bool before, bool value, ShapeOperation operation)
        {
            switch (operation)
            {
                case ShapeOperation.Subtractive:  return before && !value;
                case ShapeOperation.Intersecting: return before && value;
                default:                          return before || value;
            }
        }

        /// <summary>Whether a place is filled, given which outlines go round it. stack has room for the program's length and
        /// one more</summary>
        public static bool Run(NativeArray<ShapeInstruction> program, NativeArray<bool> inside, NativeArray<bool> stack)
        {
            var top = 0;
            stack[0] = false;
            for (int i = 0; i < program.Length; i++)
            {
                var instruction = program[i];
                switch (instruction.step)
                {
                    case ShapeStep.Outline: stack[top] = Combine(stack[top], inside[instruction.outline], instruction.operation); break;
                    case ShapeStep.Begin:   stack[++top] = false; break;
                    case ShapeStep.End:     top--; stack[top] = Combine(stack[top], stack[top + 1], instruction.operation); break;
                }
            }
            return stack[0];
        }

        /// <summary>For each outline whether it fills: it is additive, and so is each group it is in. Whatever a shape fills
        /// one of those goes round, and nothing before it in the program changes whether a place it goes round is filled.
        /// And whether it cuts: an odd number of it and its groups are subtractive, which makes it face into what it goes
        /// round</summary>
        public static void GetRoles(NativeArray<ShapeInstruction> program, NativeArray<bool> fills, NativeArray<bool> cuts)
        {
            var fillsStack = new NativeArray<bool>(program.Length + 1, Allocator.Temp);
            var cutsStack  = new NativeArray<bool>(program.Length + 1, Allocator.Temp);
            try
            {
                var top = 0;
                fillsStack[0] = true;
                cutsStack[0]  = false;
                for (int i = 0; i < program.Length; i++)
                {
                    var instruction = program[i];
                    var additive    = instruction.operation == ShapeOperation.Additive;
                    var subtractive = instruction.operation == ShapeOperation.Subtractive;
                    switch (instruction.step)
                    {
                        case ShapeStep.Outline:
                            fills[instruction.outline] = fillsStack[top] && additive;
                            cuts[instruction.outline]  = cutsStack[top] != subtractive;
                            break;
                        case ShapeStep.Begin:
                            top++;
                            fillsStack[top] = fillsStack[top - 1] && additive;
                            cutsStack[top]  = cutsStack[top - 1] != subtractive;
                            break;
                        case ShapeStep.End:
                            top--;
                            break;
                    }
                }
            }
            finally
            {
                fillsStack.Dispose();
                cutsStack.Dispose();
            }
        }

        /// <summary>The groups that are as ShapeGroup describes, of outlineCount outlines; each group that isn't is left out,
        /// and the groups in it are in its parent instead. The same array when all are</summary>
        public static ShapeGroup[] Valid(ShapeGroup[] groups, int outlineCount)
        {
            if (groups == null)
                return System.Array.Empty<ShapeGroup>();
            if (groups.Length == 0)
                return groups;
            var kept    = new List<ShapeGroup>(groups.Length);
            var keptAs  = new int[groups.Length];      // where each is in kept, -1 when left out
            var parentOf = new int[groups.Length];     // the group in kept each is in, -1 when none
            // the groups in kept open around where the last one starts, and where the last group in each ended
            var open       = new List<int>(groups.Length);
            var childEnds  = new List<int>(groups.Length) { 0 };
            var allValid   = true;
            for (int g = 0; g < groups.Length; g++)
            {
                var group  = groups[g];
                var parent = group.parent >= 0 && group.parent < g ? (keptAs[group.parent] >= 0 ? keptAs[group.parent] : parentOf[group.parent]) : -1;
                parentOf[g] = parent;
                keptAs[g]   = -1;
                var valid = group.parent >= -1 && group.parent < g && group.outlineCount >= 0 && group.firstOutline >= 0 &&
                            group.EndOutline <= outlineCount && (parent < 0 || open.Contains(parent));
                if (valid)
                {
                    while (open.Count > 0 && open[^1] != parent)
                    {
                        open.RemoveAt(open.Count - 1);
                        childEnds.RemoveAt(childEnds.Count - 1);
                    }
                    int low = parent < 0 ? 0 : kept[parent].firstOutline, high = parent < 0 ? outlineCount : kept[parent].EndOutline;
                    valid = group.firstOutline >= System.Math.Max(low, childEnds[^1]) && group.EndOutline <= high;
                }
                if (!valid)
                {
                    allValid = false;
                    continue;
                }
                childEnds[^1] = group.EndOutline;
                keptAs[g]     = kept.Count;
                allValid     &= parent == group.parent;
                group.parent  = parent;
                kept.Add(group);
                open.Add(keptAs[g]);
                childEnds.Add(group.firstOutline);
            }
            return allValid ? groups : kept.ToArray();
        }

        /// <summary>The program of outlineCount outlines, doing what operations says, in valid groups</summary>
        public static void Emit(int outlineCount, ShapeGroup[] groups, System.Func<int, ShapeOperation> operations, List<ShapeInstruction> program)
        {
            groups ??= System.Array.Empty<ShapeGroup>();
            var open = new List<int>(groups.Length);
            void Close()
            {
                program.Add(new ShapeInstruction { step = ShapeStep.End, operation = groups[open[^1]].operation });
                open.RemoveAt(open.Count - 1);
            }
            for (int o = 0, g = 0; o <= outlineCount; o++)
            {
                for (; g < groups.Length && groups[g].firstOutline == o; g++)
                {
                    while (open.Count > 0 && open[^1] != groups[g].parent)
                        Close();
                    program.Add(new ShapeInstruction { step = ShapeStep.Begin, operation = groups[g].operation });
                    open.Add(g);
                }
                if (o == outlineCount)
                    break;
                while (open.Count > 0 && !groups[open[^1]].Contains(o))
                    Close();
                program.Add(new ShapeInstruction { step = ShapeStep.Outline, operation = operations(o), outline = o });
            }
            while (open.Count > 0)
                Close();
        }
    }
}
