using System;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.Core.Calculations
{
    public class BearingPressureCalculator
    {
        public BearingPressureResult Calculate(Reaction reaction, Footing footing)
        {
            if (!reaction.IsFiniteVector ||
                !double.IsFinite(footing.LengthX) || footing.LengthX <= 0 ||
                !double.IsFinite(footing.WidthY) || footing.WidthY <= 0 ||
                !double.IsFinite(footing.DepthOfFoundation) || footing.DepthOfFoundation < 0 ||
                !double.IsFinite(footing.ConcreteDensity) || footing.ConcreteDensity < 0 ||
                !double.IsFinite(footing.SoilDensity) || footing.SoilDensity < 0)
                throw new ArgumentException("Invalid force vector, footing geometry or density.");

            // Self weight of footing and backfill
            double area = footing.LengthX * footing.WidthY;
            
            // Assuming average density of concrete and soil above footing
            double selfWeight = area * footing.DepthOfFoundation * ((footing.ConcreteDensity + footing.SoilDensity) / 2.0);
            
            double totalAxialLoad = reaction.Fz + selfWeight;

            // P/A
            double directPressure = totalAxialLoad / area;

            // Moments at the base of the footing
            // The column reaction moments are Mx and My.
            // Additionally, shear forces create moments at the base.
            double totalMx = Math.Abs(reaction.Mx) + Math.Abs(reaction.Fy * footing.DepthOfFoundation);
            double totalMy = Math.Abs(reaction.My) + Math.Abs(reaction.Fx * footing.DepthOfFoundation);

            // Section moduli
            double zx = (footing.LengthX * Math.Pow(footing.WidthY, 2)) / 6.0;
            double zy = (footing.WidthY * Math.Pow(footing.LengthX, 2)) / 6.0;

            double bendingPressureX = totalMx / zx;
            double bendingPressureY = totalMy / zy;

            double maxPressure = directPressure + bendingPressureX + bendingPressureY;
            double minPressure = directPressure - bendingPressureX - bendingPressureY;

            if (!double.IsFinite(maxPressure) || !double.IsFinite(minPressure) ||
                !double.IsFinite(area) || area <= 0 || !double.IsFinite(zx) || !double.IsFinite(zy) ||
                zx <= 0 || zy <= 0)
                throw new ArgumentException("Computed bearing pressure or section properties are outside the finite range.");

            bool hasTension = minPressure < 0;
            bool hasUplift = totalAxialLoad < 0;

            return new BearingPressureResult
            {
                DirectPressure = directPressure,
                BendingPressureX = bendingPressureX,
                BendingPressureY = bendingPressureY,
                MaxPressure = maxPressure,
                MinPressure = minPressure,
                AveragePressure = directPressure, // simplifies average
                HasTension = hasTension,
                HasUplift = hasUplift,
                // Estimated backfill alone cannot qualify an upward action for automatic design.
                IsSafe = footing.IsGrossBearingCapacityConfirmed && reaction.IsCompressive && !hasTension && !hasUplift &&
                         double.IsFinite(footing.GrossAllowableBearingCapacity) &&
                         maxPressure <= footing.GrossAllowableBearingCapacity
            };
        }
    }
}
