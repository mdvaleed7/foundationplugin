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
            if (!baseFooting.IsGrossBearingCapacityConfirmed || allReactions.Any(r => !r.IsCompressive || !r.HasExplicitCombinationType))
                throw new ArgumentException("Automatic design requires compressive reactions.");

            // 1. Separate Service and Ultimate
            var serviceReactions = allReactions.Where(r => r.CombinationType == LoadCombinationType.Service).ToList();
            var ultimateReactions = allReactions.Where(r => r.CombinationType == LoadCombinationType.Ultimate).ToList();
            if (serviceReactions.Count == 0)
                throw new ArgumentException("Optimization requires at least one compressive service reaction.");
            if (ultimateReactions.Count == 0)
                throw new ArgumentException("Optimization requires at least one compressive ultimate reaction.");

            // 2. Initial size to satisfy bearing pressure (service)
            var initialFooting = _sizer.SizeFooting(serviceReactions, baseFooting, forceSquare: false);

            double bestCost = double.MaxValue;
            Footing? bestFooting = null;

            // Search space:
            // Length/Width increments of 100mm from initial up to +1.0m
            // Depth increments of 50mm from 300mm up to 1000mm (integer steps avoid float drift)
            double L_start = initialFooting.LengthX;
            double W_start = initialFooting.WidthY;

            for (int li = 0; li <= 10; li++)
            {
                double L = Math.Round(L_start + li * 0.1, 4);
                for (int wi = 0; wi <= 10; wi++)
                {
                    double W = Math.Round(W_start + wi * 0.1, 4);
                    for (int di = 0; di <= 14; di++)
                    {
                        double D = Math.Round(0.30 + di * 0.05, 4);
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
                            GrossAllowableBearingCapacity = baseFooting.GrossAllowableBearingCapacity,
                            IsGrossBearingCapacityConfirmed = baseFooting.IsGrossBearingCapacityConfirmed,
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
            // Net factored upward soil pressure (excluding footing/soil self-weight which is locally balanced by gravity).
            double effectiveDepth = footing.Thickness - footing.ClearCover - 0.016; // approx 16mm bar dia
            if (effectiveDepth <= 0) return false;

            double area = footing.LengthX * footing.WidthY;
            double zx = (footing.LengthX * Math.Pow(footing.WidthY, 2)) / 6.0;
            double zy = (footing.WidthY * Math.Pow(footing.LengthX, 2)) / 6.0;

            foreach (var u in ultimateReactions)
            {
                double netAvgPressure = u.Fz / area;
                double totalMx = Math.Abs(u.Mx) + Math.Abs(u.Fy * footing.DepthOfFoundation);
                double totalMy = Math.Abs(u.My) + Math.Abs(u.Fx * footing.DepthOfFoundation);
                double bendingX = totalMx / zx;
                double bendingY = totalMy / zy;

                double netMinPressure = netAvgPressure - bendingX - bendingY;
                if (netMinPressure < 0) return false; // partial contact requires dedicated nonlinear analysis

                double netMaxPressure = netAvgPressure + bendingX + bendingY;

                // Check Punching using net average factored soil pressure (not gross max pressure, which would unconservatively over-deduct upward relief)
                if (!_designCalc.CheckPunchingShear(u.Fz, netAvgPressure, footing.ColumnLengthX, footing.ColumnWidthY, effectiveDepth, footing.ConcreteGrade))
                    return false;

                // Check One Way Shear (X dir) conservatively with net maximum factored pressure
                if (!_designCalc.CheckOneWayShear(netMaxPressure, footing.LengthX, footing.ColumnLengthX, footing.WidthY, effectiveDepth, GetTc(footing.ConcreteGrade)))
                    return false;

                // Check One Way Shear (Y dir)
                if (!_designCalc.CheckOneWayShear(netMaxPressure, footing.WidthY, footing.ColumnWidthY, footing.LengthX, effectiveDepth, GetTc(footing.ConcreteGrade)))
                    return false;

                // Moment X — reject over-reinforced depth cleanly instead of throwing out of optimization
                double Mx = _designCalc.CalculateBendingMoment(netMaxPressure, footing.LengthX, footing.ColumnLengthX, footing.WidthY);
                if (!_designCalc.TryCalculateRequiredAst(Mx, footing.WidthY, effectiveDepth, footing.ConcreteGrade, footing.SteelGrade, out double astX, out _))
                    return false;
                requiredAstX = Math.Max(requiredAstX, astX);

                // Moment Y
                double My = _designCalc.CalculateBendingMoment(netMaxPressure, footing.WidthY, footing.ColumnWidthY, footing.LengthX);
                if (!_designCalc.TryCalculateRequiredAst(My, footing.LengthX, effectiveDepth, footing.ConcreteGrade, footing.SteelGrade, out double astY, out _))
                    return false;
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
