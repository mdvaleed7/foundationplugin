using System;
using System.Collections.Generic;
using System.Linq;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.Core.Calculations
{
    public class FootingSizer
    {
        private readonly BearingPressureCalculator _bearingPressureCalculator;

        public FootingSizer()
        {
            _bearingPressureCalculator = new BearingPressureCalculator();
        }

        public Footing SizeFooting(List<Reaction> serviceReactions, Footing baseFootingParams, bool forceSquare = false)
        {
            if (serviceReactions.Count == 0 || serviceReactions.Any(r => !r.IsCompressive || r.CombinationType != LoadCombinationType.Service))
                throw new ArgumentException("Sizing requires compressive service reactions.");
            if (!baseFootingParams.IsGrossBearingCapacityConfirmed || !double.IsFinite(baseFootingParams.GrossAllowableBearingCapacity) ||
                baseFootingParams.GrossAllowableBearingCapacity <= 0)
                throw new ArgumentException("A positive finite bearing capacity is required.");

            // 1. Initial Area Guess (assuming 10% extra for self weight)
            double requiredArea = serviceReactions.Max(r => r.Fz) * 1.1 / baseFootingParams.GrossAllowableBearingCapacity;
            
            double lengthX, widthY;
            if (forceSquare)
            {
                lengthX = widthY = Math.Ceiling(Math.Sqrt(requiredArea) / 0.1) * 0.1; // Round up to nearest 100mm
            }
            else
            {
                // Try to maintain column aspect ratio
                double colRatio = baseFootingParams.ColumnLengthX / (baseFootingParams.ColumnWidthY == 0 ? 0.3 : baseFootingParams.ColumnWidthY);
                if (colRatio <= 0 || double.IsInfinity(colRatio)) colRatio = 1.0;

                widthY = Math.Sqrt(requiredArea / colRatio);
                lengthX = widthY * colRatio;

                widthY = Math.Ceiling(widthY / 0.1) * 0.1;
                lengthX = Math.Ceiling(lengthX / 0.1) * 0.1;
            }

            baseFootingParams.LengthX = lengthX;
            baseFootingParams.WidthY = widthY;
            baseFootingParams.Thickness = 0.3; // Minimum starting thickness

            // 2. Iterate to satisfy bearing pressure for ALL service combinations
            bool allSafe = false;
            int maxIterations = 50;
            int iter = 0;

            while (!allSafe && iter < maxIterations)
            {
                allSafe = true;
                foreach (var reaction in serviceReactions)
                {
                    var result = _bearingPressureCalculator.Calculate(reaction, baseFootingParams);
                    if (!result.IsSafe || result.HasTension)
                    {
                        allSafe = false;
                        
                        // Increase dimensions depending on which moment is causing failure, or both
                        if (result.HasTension)
                        {
                            // Target the axis producing higher bending pressure (includes shear * Df overturning moments).
                            if (result.BendingPressureX > result.BendingPressureY)
                                baseFootingParams.WidthY = Math.Round(baseFootingParams.WidthY + 0.1, 4);
                            else
                                baseFootingParams.LengthX = Math.Round(baseFootingParams.LengthX + 0.1, 4);
                        }
                        else
                        {
                            // Just exceeding bearing capacity
                            baseFootingParams.LengthX = Math.Round(baseFootingParams.LengthX + 0.1, 4);
                            baseFootingParams.WidthY = Math.Round(baseFootingParams.WidthY + 0.1, 4);
                        }

                        if (forceSquare)
                        {
                            double maxDim = Math.Max(baseFootingParams.LengthX, baseFootingParams.WidthY);
                            baseFootingParams.LengthX = baseFootingParams.WidthY = maxDim;
                        }
                        
                        break; // Re-evaluate all combinations with new size
                    }
                }
                iter++;
            }

            if (!allSafe) throw new InvalidOperationException("No verified bearing size within the iteration limit.");
            return baseFootingParams;
        }
    }
}
