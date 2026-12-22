using System;
using System.Reflection;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A placement tool painting what is drawn as it does while a box is drawn: with the generator made of the box
    public static class PlacementPaint
    {
        public static Definition Paint<Definition>(this ChiselBoundsPlacementTool<Definition> tool, IChiselHandles handles, Bounds bounds)
            where Definition : IChiselNodeGenerator, new()
        {
            var definition = new Definition();
            tool.PlacePreview(ref definition, bounds);
            tool.OnPaint(handles, bounds, definition);
            return definition;
        }

        static readonly MethodInfo kPaint = typeof(PlacementPaint).GetMethod(nameof(Paint), BindingFlags.Public | BindingFlags.Static);

        // the same, for a tool known only as a ScriptableObject: any of the bounds placement tools
        public static IChiselNodeGenerator PaintAny(ScriptableObject tool, IChiselHandles handles, Bounds bounds)
        {
            for (var type = tool.GetType(); type != null; type = type.BaseType)
            {
                if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ChiselBoundsPlacementTool<>))
                    continue;
                var paint = kPaint.MakeGenericMethod(type.GetGenericArguments()[0]);
                try { return (IChiselNodeGenerator)paint.Invoke(null, new object[] { tool, handles, bounds }); }
                catch (TargetInvocationException exception) when (exception.InnerException != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                    throw;
                }
            }
            throw new ArgumentException($"{tool.GetType().Name} isn't a bounds placement tool");
        }
    }
}
