using System;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.Core.Calculations
{
    public class IS456Design
    {
        // Calculate Bending Moment for isolated footing (Critical section at face of column)
        public double CalculateBendingMoment(double factoredPressure, double length, double columnDimension, double width)
        {
            // Cantilever length from face of column
            double cantileverLength = (length - columnDimension) / 2.0;
            if (cantileverLength <= 0) return 0;

            // Moment = w * L^2 / 2
            // Factored pressure is in kN/m2.
            // Moment for the entire width of the footing
            double moment = factoredPressure * width * Math.Pow(cantileverLength, 2) / 2.0;
            return moment;
        }

        // Calculate Required Reinforcement Area (Ast) as per IS 456 Annex G
        public double CalculateRequiredAst(double ultimateMoment, double width, double effectiveDepth, double fck, double fy)
        {
            if (!TryCalculateRequiredAst(ultimateMoment, width, effectiveDepth, fck, fy, out double ast, out string error))
            {
                throw new InvalidOperationException(error);
            }
            return ast;
        }

        // Non-throwing variant for optimization loops so over-reinforced shallow sections can advance to deeper trials
        public bool TryCalculateRequiredAst(double ultimateMoment, double width, double effectiveDepth, double fck, double fy, out double ast, out string error)
        {
            ast = 0;
            error = string.Empty;

            if (!double.IsFinite(ultimateMoment) || ultimateMoment < 0 ||
                !double.IsFinite(width) || width <= 0 ||
                !double.IsFinite(effectiveDepth) || effectiveDepth <= 0 ||
                !double.IsFinite(fck) || fck <= 0 ||
                !double.IsFinite(fy) || fy <= 0)
            {
                error = "Invalid section dimensions or material grades.";
                return false;
            }

            // Convert to N and mm
            double Mu = ultimateMoment * 1e6; // N-mm
            double b = width * 1000; // mm
            double d = effectiveDepth * 1000; // mm

            // Limiting neutral axis depth ratio xu,max/d per IS 456:2000 Cl. 38.1 Note
            double xumax_d = fy <= 250.0 ? 0.53
                           : fy <= 415.0 ? 0.48
                           : fy <= 500.0 ? 0.46
                           : 700.0 / (1100.0 + 0.87 * fy);

            double Mulim = 0.36 * xumax_d * (1 - 0.42 * xumax_d) * fck * b * Math.Pow(d, 2);

            if (Mu > Mulim)
            {
                error = "Section is over-reinforced. Increase depth.";
                return false;
            }

            // Ast = (0.5 * fck / fy) * (1 - sqrt(1 - 4.6 * Mu / (fck * b * d^2))) * b * d
            double radical = 1 - (4.6 * Mu) / (fck * b * d * d);
            if (radical < 0)
            {
                error = "Invalid section dimensions.";
                return false;
            }

            double reqAst = (0.5 * fck / fy) * (1 - Math.Sqrt(radical)) * b * d;

            // Minimum Ast for footing per IS 456:2000 Cl. 26.5.2.1 (0.15% mild steel, 0.12% HYSD)
            double minRatio = fy <= 250.0 ? 0.0015 : 0.0012;
            double minAst = minRatio * b * (effectiveDepth * 1000 + 50); // assuming overall depth = d + 50

            ast = Math.Max(reqAst, minAst);
            return true;
        }

        // One Way Shear Check (Critical section at 'd' from face of column)
        public bool CheckOneWayShear(double factoredPressure, double length, double columnDimension, double width, double effectiveDepth, double tc)
        {
            if (!double.IsFinite(factoredPressure) || factoredPressure < 0 ||
                !double.IsFinite(length) || length <= 0 ||
                !double.IsFinite(columnDimension) || columnDimension < 0 ||
                !double.IsFinite(width) || width <= 0 ||
                !double.IsFinite(effectiveDepth) || effectiveDepth <= 0 ||
                !double.IsFinite(tc) || tc <= 0)
            {
                return false;
            }

            double cantileverLength = (length - columnDimension) / 2.0;
            double shearLength = cantileverLength - effectiveDepth;
            
            if (shearLength <= 0) return true; // Critical section is outside the footing

            double vu = factoredPressure * width * shearLength; // kN
            double tau_v = (vu * 1000) / (width * 1000 * effectiveDepth * 1000); // N/mm2

            return tau_v <= tc;
        }

        // Punching Shear Check (Critical section at 'd/2' from face of column)
        public bool CheckPunchingShear(double factoredAxialLoad, double factoredPressure, double colLength, double colWidth, double effectiveDepth, double fck)
        {
            if (!double.IsFinite(factoredAxialLoad) ||
                !double.IsFinite(factoredPressure) || factoredPressure < 0 ||
                !double.IsFinite(colLength) || colLength <= 0 ||
                !double.IsFinite(colWidth) || colWidth <= 0 ||
                !double.IsFinite(effectiveDepth) || effectiveDepth <= 0 ||
                !double.IsFinite(fck) || fck <= 0)
            {
                return false;
            }

            double perimeterX = colLength + effectiveDepth;
            double perimeterY = colWidth + effectiveDepth;

            double punchingPerimeter = 2 * (perimeterX + perimeterY);
            double punchingArea = perimeterX * perimeterY;

            // Upward force causing punching = Total Load - (Net Average Factored Pressure * Punching Area)
            double punchingForce = Math.Max(0.0, factoredAxialLoad - (factoredPressure * punchingArea)); // kN
            
            double tau_v = (punchingForce * 1000) / (punchingPerimeter * 1000 * effectiveDepth * 1000); // N/mm2

            // Allowable punching shear stress = ks * tc (IS 456:2000 Cl. 31.6.3.1)
            // tc = 0.25 * sqrt(fck), beta_c = short side / long side of column
            double tc = 0.25 * Math.Sqrt(fck);
            double shortSide = Math.Min(colLength, colWidth);
            double longSide = Math.Max(colLength, colWidth);
            double ks = Math.Min(1.0, 0.5 + (shortSide / longSide));

            double allowableStress = ks * tc;

            return tau_v <= allowableStress;
        }

        // Stability Check: Sliding
        public bool CheckSliding(double totalVerticalLoad, double totalHorizontalShear, double frictionCoefficient = 0.5)
        {
            if (!double.IsFinite(totalVerticalLoad) || !double.IsFinite(totalHorizontalShear) ||
                !double.IsFinite(frictionCoefficient) || frictionCoefficient < 0)
                return false;

            double shearMag = Math.Abs(totalHorizontalShear);
            if (shearMag == 0) return totalVerticalLoad >= 0;
            if (totalVerticalLoad <= 0 || frictionCoefficient == 0) return false;

            double resistingForce = totalVerticalLoad * frictionCoefficient;
            double fos = resistingForce / shearMag;
            return fos >= 1.5; // IS 1904 requirement
        }

        // Stability Check: Overturning
        public bool CheckOverturning(double stabilizingMoment, double overturningMoment)
        {
            if (!double.IsFinite(stabilizingMoment) || !double.IsFinite(overturningMoment))
                return false;

            double otMag = Math.Abs(overturningMoment);
            if (otMag == 0) return stabilizingMoment >= 0;
            if (stabilizingMoment <= 0) return false;

            double fos = stabilizingMoment / otMag;
            return fos >= 1.5; // IS 1904 requirement
        }
    }
}
