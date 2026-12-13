using System;
using System.Collections.Generic;
using System.Linq;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Calculations;

namespace FoundationDesigner.Core.Optimization
{
    public class FootingOptimizer
    {
        private readonly BearingPressureCalculator _bearingPressureCalc = new BearingPressureCalculator();
        private readonly IS456Design _designCalc = new IS456Design();
        private readonly FootingSizer _sizer = new FootingSizer();

        public Footing Optimize(List<Reaction> allReactions, Footing baseFooting, double concreteUnitCost, double steelUnitCost)
        {
            if (allReactions.Any(r => !r.IsCompressive))
                throw new ArgumentException("Automatic design requires compressive reactions.");

            // 1. Separate Service and Ultimate
            var serviceReactions = allReactions.Where(r => new LoadCombination(r.LoadCombination).Type == LoadCombinationType.Service).ToList();
            var ultimateReactions = allReactions.Where(r => new LoadCombination(r.LoadCombination).Type == LoadCombinationType.Ultimate).ToList();

            // 2. Initial size to satisfy bearing pressure (service)
            var initialFooting = _sizer.SizeFooting(serviceReactions, baseFooting, forceSquare: false);

            double bestCost = double.MaxValue;
            Footing? bestFooting = null;

            // Search space:
            // Length/Width increments of 100mm from initial up to +1.0m
            // Depth increments of 50mm from 300mm up to 1000mm
            
            double L_start = initialFooting.LengthX;
            double W_start = initialFooting.WidthY;
            
            for (double L = L_start; L <= L_start + 1.0; L += 0.1)
            {
                for (double W = W_start; W <= W_start + 1.0; W += 0.1)
                {
                    for (double D = 0.3; D <= 1.0; D += 0.05)
                    {
                        var candidate = new Footing
                        {
                            Id = baseFooting.Id,
                            LengthX = L,
                            WidthY = W,
                            Thickness = D,
                            ColumnLengthX = baseFooting.ColumnLengthX,
                            ColumnWidthY = baseFooting.ColumnWidthY,
                            ConcreteGrade = baseFooting.ConcreteGrade,
                            SteelGrade = baseFooting.SteelGrade,
                            ClearCover = baseFooting.ClearCover,
                            NetAllowableBearingCapacity = baseFooting.NetAllowableBearingCapacity,
                            SoilDensity = baseFooting.SoilDensity,
                            ConcreteDensity = baseFooting.ConcreteDensity,
                            DepthOfFoundation = baseFooting.DepthOfFoundation
                        };

                        if (IsSafe(candidate, serviceReactions, ultimateReactions, out double requiredAstX, out double requiredAstY))
                        {
                            double concreteVol = L * W * D;
                            // Estimate steel weight: density = 7850 kg/m3. Ast is in mm2.
                            // Volume of steel = Ast * Length / 1e6
                            double steelWeightX = (requiredAstX * L / 1e6) * 7850; 
                            double steelWeightY = (requiredAstY * W / 1e6) * 7850;
                            double totalSteelWeight = steelWeightX + steelWeightY;

                            double cost = (concreteVol * concreteUnitCost) + (totalSteelWeight * steelUnitCost);

                            if (cost < bestCost)
                            {
                                bestCost = cost;
                                bestFooting = candidate;
                            }
                        }
                    }
                }
            }

            return bestFooting ?? throw new InvalidOperationException("No candidate passed the footing checks.");
        }

        private bool IsSafe(Footing footing, List<Reaction> serviceReactions, List<Reaction> ultimateReactions, out double requiredAstX, out double requiredAstY)
        {
            requiredAstX = 0;
            requiredAstY = 0;

            // 1. Check Service Bearing Pressure
            foreach (var s in serviceReactions)
            {
                var bp = _bearingPressureCalc.Calculate(s, footing);
                if (!bp.IsSafe || bp.HasTension) return false;
            }

            // 2. Check Ultimate Design (Moment, Shear, Punching)
            double effectiveDepth = footing.Thickness - footing.ClearCover - 0.016; // approx 16mm bar dia
            
            foreach (var u in ultimateReactions)
            {
                // We use simplified uniform pressure for structural checks conservatively using max pressure
                var bp = _bearingPressureCalc.Calculate(u, footing);
                if (bp.HasTension || bp.HasUplift) return false;
                double factoredPressure = bp.MaxPressure;

                // Check Punching
                if (!_designCalc.CheckPunchingShear(u.Fz, factoredPressure, footing.ColumnLengthX, footing.ColumnWidthY, effectiveDepth, footing.ConcreteGrade))
                    return false;

                // Check One Way Shear (X dir)
                if (!_designCalc.CheckOneWayShear(factoredPressure, footing.LengthX, footing.ColumnLengthX, footing.WidthY, effectiveDepth, GetTc(footing.ConcreteGrade)))
                    return false;

                // Check One Way Shear (Y dir)
                if (!_designCalc.CheckOneWayShear(factoredPressure, footing.WidthY, footing.ColumnWidthY, footing.LengthX, effectiveDepth, GetTc(footing.ConcreteGrade)))
                    return false;

                // Moment X
                double Mx = _designCalc.CalculateBendingMoment(factoredPressure, footing.LengthX, footing.ColumnLengthX, footing.WidthY);
                double astX = _designCalc.CalculateRequiredAst(Mx, footing.WidthY, effectiveDepth, footing.ConcreteGrade, footing.SteelGrade);
                requiredAstX = Math.Max(requiredAstX, astX);

                // Moment Y
                double My = _designCalc.CalculateBendingMoment(factoredPressure, footing.WidthY, footing.ColumnWidthY, footing.LengthX);
                double astY = _designCalc.CalculateRequiredAst(My, footing.LengthX, effectiveDepth, footing.ConcreteGrade, footing.SteelGrade);
                requiredAstY = Math.Max(requiredAstY, astY);
            }

            return true;
        }

        // Simplified tc assuming minimum steel 0.15% for conservative estimate
        private double GetTc(double fck)
        {
            if (fck <= 20) return 0.28;
            if (fck == 25) return 0.29;
            return 0.29; // approximate minimum tc
        }
    }
}
