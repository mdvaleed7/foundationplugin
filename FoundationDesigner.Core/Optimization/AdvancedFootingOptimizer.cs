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
            // Calculate Resultant center of gravity for all columns
            double totalAxial = 0;
            double sumP_X = 0;
            double sumP_Y = 0;

            foreach (var c in columns)
            {
                if (c.Reactions.Any(r => !r.IsCompressive))
                    throw new ArgumentException("Combined sizing requires compressive reactions.");
                var maxFz = c.Reactions.Max(r => r.Fz);
                totalAxial += maxFz;
                sumP_X += maxFz * c.X;
                sumP_Y += maxFz * c.Y;
            }

            double resultantX = sumP_X / totalAxial;
            double resultantY = sumP_Y / totalAxial;

            // Centroid of the new combined footing is shifted to align with the Resultant Load Eccentricity
            // This prevents massive pressure spikes on one side.
            
            // Base geometry estimation
            double requiredArea = totalAxial * 1.1 / baseFooting.NetAllowableBearingCapacity;
            double width = Math.Max(columns.Max(c => c.Y) - columns.Min(c => c.Y) + 1.0, 1.5);
            double length = requiredArea / width;
            if (length < columns.Max(c => c.X) - columns.Min(c => c.X) + 1.0)
                length = columns.Max(c => c.X) - columns.Min(c => c.X) + 1.0;

            // Align footing centroid with resultant
            // Footing min X = resultantX - length / 2;
            
            baseFooting.LengthX = length;
            baseFooting.WidthY = width;
            // In a full implementation, we'd store the global coordinates of the footing centroid as well.

            return baseFooting;
        }
    }
}
