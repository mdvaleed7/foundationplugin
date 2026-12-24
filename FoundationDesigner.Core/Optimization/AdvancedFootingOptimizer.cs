using System;
using System.Collections.Generic;
using System.Linq;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Calculations;

namespace FoundationDesigner.Core.Optimization
{
    public class AdvancedFootingOptimizer
    {
        public Footing OptimizeCombined(List<Column> columns, Footing baseFooting, double concreteCost, double steelCost)
        {
            if (columns == null || columns.Count < 2)
                throw new ArgumentException("Combined footing sizing requires at least two columns.");
            if (!baseFooting.IsGrossBearingCapacityConfirmed || !double.IsFinite(baseFooting.GrossAllowableBearingCapacity) || baseFooting.GrossAllowableBearingCapacity <= 0)
                throw new ArgumentException("A positive finite bearing capacity is required.");

            // Calculate Resultant center of gravity for all columns (compressive service loads)
            double totalAxial = 0;
            double sumP_X = 0;
            double sumP_Y = 0;

            foreach (var c in columns)
            {
                var service = c.Reactions.Where(r => r.CombinationType == LoadCombinationType.Service).ToList();
                if (service.Count == 0 || c.Reactions.Any(r => !r.HasExplicitCombinationType || !r.IsCompressive))
                    throw new ArgumentException("Combined sizing requires compressive reactions.");
                var maxFz = service.Max(r => r.Fz);
                totalAxial += maxFz;
                sumP_X += maxFz * c.X;
                sumP_Y += maxFz * c.Y;
            }

            if (totalAxial <= 0)
                throw new ArgumentException("Total compressive axial load must be strictly positive.");

            double resultantX = sumP_X / totalAxial;
            double resultantY = sumP_Y / totalAxial;

            // Ensure footing centered on resultant covers every column with >= 0.5 m edge projection
            double maxHalfSpanX = columns.Max(c => Math.Abs(c.X - resultantX) + Math.Max(c.LengthX, 0.3) / 2.0 + 0.5);
            double maxHalfSpanY = columns.Max(c => Math.Abs(c.Y - resultantY) + Math.Max(c.WidthY, 0.3) / 2.0 + 0.5);

            double minLengthX = Math.Ceiling((2.0 * maxHalfSpanX) / 0.1) * 0.1;
            double minWidthY = Math.Ceiling((2.0 * maxHalfSpanY) / 0.1) * 0.1;

            // Self-weight overburden reduces available net bearing capacity
            double overburden = baseFooting.DepthOfFoundation * ((baseFooting.ConcreteDensity + baseFooting.SoilDensity) / 2.0);
            double effectiveSbc = baseFooting.GrossAllowableBearingCapacity - overburden;
            if (effectiveSbc <= 0)
                throw new InvalidOperationException("Overburden pressure alone exceeds allowable bearing capacity.");

            double requiredArea = totalAxial / effectiveSbc;
            double length = minLengthX;
            double width = Math.Max(minWidthY, Math.Ceiling((requiredArea / length) / 0.1) * 0.1);

            baseFooting.LengthX = Math.Round(length, 4);
            baseFooting.WidthY = Math.Round(width, 4);
            return baseFooting;
        }
    }
}
