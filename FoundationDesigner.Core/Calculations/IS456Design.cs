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
            // Convert to N and mm
            double Mu = ultimateMoment * 1e6; // N-mm
            double b = width * 1000; // mm
            double d = effectiveDepth * 1000; // mm

            // Limiting Moment
            double xumax_d = 0.48; // For Fe 415, using 0.48 as average or 0.46 for Fe 500. Let's use 0.48 for Fe415.
            if (fy >= 500) xumax_d = 0.46;
            
            double Mulim = 0.36 * xumax_d * (1 - 0.42 * xumax_d) * fck * b * Math.Pow(d, 2);

            if (Mu > Mulim)
            {
                throw new InvalidOperationException("Section is over-reinforced. Increase depth.");
            }

            // Ast = (0.5 * fck / fy) * (1 - sqrt(1 - 4.6 * Mu / (fck * b * d^2))) * b * d
            double radical = 1 - (4.6 * Mu) / (fck * b * d * d);
            if (radical < 0) throw new InvalidOperationException("Invalid section dimensions.");

            double ast = (0.5 * fck / fy) * (1 - Math.Sqrt(radical)) * b * d;

            // Minimum Ast for footing (0.12% for HYSD bars)
            double minAst = 0.0012 * b * (effectiveDepth * 1000 + 50); // assuming overall depth = d + 50
            
            return Math.Max(ast, minAst);
        }

        // One Way Shear Check (Critical section at 'd' from face of column)
        public bool CheckOneWayShear(double factoredPressure, double length, double columnDimension, double width, double effectiveDepth, double tc)
        {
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
            double perimeterX = colLength + effectiveDepth;
            double perimeterY = colWidth + effectiveDepth;

            double punchingPerimeter = 2 * (perimeterX + perimeterY);
            double punchingArea = perimeterX * perimeterY;

            // Upward force causing punching = Total Load - (Pressure * Punching Area)
            double punchingForce = factoredAxialLoad - (factoredPressure * punchingArea); // kN
            
            double tau_v = (punchingForce * 1000) / (punchingPerimeter * 1000 * effectiveDepth * 1000); // N/mm2

            // Allowable punching shear stress = ks * tc
            // tc = 0.25 * sqrt(fck)
            double tc = 0.25 * Math.Sqrt(fck);
            double ks = 0.5 + (colWidth / colLength); // ratio of short to long side
            if (ks > 1.0) ks = 1.0;

            double allowableStress = ks * tc;

            return tau_v <= allowableStress;
        }

        // Stability Check: Sliding
        public bool CheckSliding(double totalVerticalLoad, double totalHorizontalShear, double frictionCoefficient = 0.5)
        {
            if (totalHorizontalShear <= 0) return true;
            double resistingForce = totalVerticalLoad * frictionCoefficient;
            double fos = resistingForce / totalHorizontalShear;
            return fos >= 1.5; // IS 1904 requirement
        }

        // Stability Check: Overturning
        public bool CheckOverturning(double stabilizingMoment, double overturningMoment)
        {
            if (overturningMoment <= 0) return true;
            double fos = stabilizingMoment / overturningMoment;
            return fos >= 1.5; // IS 1904 requirement
        }
    }
}
