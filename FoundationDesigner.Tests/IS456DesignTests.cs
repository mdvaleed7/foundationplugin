using System;
using System.Collections.Generic;
using Xunit;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Optimization;

namespace FoundationDesigner.Tests
{
    public class IS456DesignTests
    {
        [Fact]
        public void CalculateBendingMoment_ReturnsCorrectValue()
        {
            var design = new IS456Design();
            double pressure = 200; // kN/m2
            double length = 2.0; // m
            double colDim = 0.4; // m
            double width = 2.0; // m

            // Cantilever length = (2 - 0.4)/2 = 0.8m
            // Moment = 200 * 2 * (0.8^2)/2 = 400 * 0.64 / 2 = 128 kN-m
            double moment = design.CalculateBendingMoment(pressure, length, colDim, width);

            Assert.Equal(128.0, moment, 3);
        }

        [Fact]
        public void CheckPunchingShear_ReturnsSafe_WhenForceIsLow()
        {
            var design = new IS456Design();
            double axial = 1500; // kN
            double pressure = 300; // kN/m2
            double colL = 0.4;
            double colW = 0.4;
            double effD = 0.45; // m
            double fck = 25; // MPa

            // tc = 0.25 * sqrt(25) = 1.25 N/mm2
            // ks = 1.0 (square col)
            // Allowable = 1.25 N/mm2
            // Perimeter = 2 * (0.85 + 0.85) = 3.4m
            // Area = 0.85 * 0.85 = 0.7225 m2
            // Punching force = 1500 - (300 * 0.7225) = 1500 - 216.75 = 1283.25 kN
            // tau = 1283.25 * 1000 / (3.4 * 1000 * 0.45 * 1000) = 1283250 / 1530000 = 0.838 N/mm2
            // 0.838 <= 1.25 -> Safe

            bool isSafe = design.CheckPunchingShear(axial, pressure, colL, colW, effD, fck);
            
            Assert.True(isSafe);
        }

        [Fact]
        public void CheckPunchingShear_UsesShortOverLongSide_IndependentOfColumnOrientation()
        {
            var design = new IS456Design();
            // IS 456:2000 Cl. 31.6.3.1: 0.3m x 0.9m column -> beta_c = 0.3/0.9 = 1/3 -> ks = 0.5 + 1/3 = 0.8333
            // fck = 25 MPa -> tc = 1.25 MPa -> ks*tc = 1.0417 MPa
            // d = 0.40 m -> perimeter = 2*(0.70 + 1.30) = 4.0 m -> area = 0.91 m2
            // Pu = 2100 kN, net avg q = 250 kPa -> Vp = 2100 - 227.5 = 1872.5 kN
            // tau_v = 1872.5 / (4.0 * 0.40 * 1000) = 1.1703 MPa > 1.0417 MPa (FAIL)
            // Previously colWidth/colLength = 0.9/0.3 = 3.0 capped ks to 1.0 (1.25 MPa) and wrongly returned SAFE!
            Assert.False(design.CheckPunchingShear(2100, 250, 0.9, 0.3, 0.40, 25));
            Assert.False(design.CheckPunchingShear(2100, 250, 0.3, 0.9, 0.40, 25));
        }

        [Fact]
        public void CheckSlidingAndOverturning_UseMagnitudesForSignedLateralActions()
        {
            var design = new IS456Design();
            // Negative signed shear or overturning moment must not bypass stability checks.
            Assert.False(design.CheckSliding(300, -200, 0.5)); // FOS = 150/200 = 0.75 < 1.5
            Assert.True(design.CheckSliding(600, -200, 0.5));  // FOS = 300/200 = 1.50 >= 1.5
            Assert.False(design.CheckOverturning(200, -200));  // FOS = 1.00 < 1.5
            Assert.True(design.CheckOverturning(300, -200));   // FOS = 1.50 >= 1.5
        }

        [Fact]
        public void CalculateRequiredAst_UsesMildSteelLimitsForFe250()
        {
            var design = new IS456Design();
            // IS 456 Cl. 26.5.2.1: min Ast = 0.15% of gross area for Fe250 vs 0.12% for Fe415/500
            double ast250 = design.CalculateRequiredAst(1.0, 1.0, 0.45, 25, 250);
            double ast500 = design.CalculateRequiredAst(1.0, 1.0, 0.45, 25, 500);
            Assert.Equal(0.0015 * 1000 * 500, ast250, 2);
            Assert.Equal(0.0012 * 1000 * 500, ast500, 2);
        }

        [Fact]
        public void FootingOptimizer_AdvancesDepthInsteadOfCrashingWhenShallowTrialIsOverReinforced()
        {
            var optimizer = new FootingOptimizer();
            var reactions = new List<Reaction>
            {
                new() { Node = "C1", LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1200, Mx = 40, My = 30 },
                new() { Node = "C1", LoadCombination = "1.5(DL+LL)", CombinationType = LoadCombinationType.Ultimate, Fz = 1800, Mx = 60, My = 45 }
            };
            var baseFooting = new Footing
            {
                Id = "F1",
                ColumnLengthX = 0.4,
                ColumnWidthY = 0.4,
                ConcreteGrade = 25,
                SteelGrade = 500,
                ClearCover = 0.05,
                IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 200,
                SoilDensity = 18,
                ConcreteDensity = 25,
                DepthOfFoundation = 1.5
            };

            var best = optimizer.Optimize(reactions, baseFooting, concreteUnitCost: 6000, steelUnitCost: 70);
            Assert.True(best.Thickness > 0.30, $"Expected depth > 0.30m for Pu=1800 kN, got {best.Thickness}m");
            Assert.True(best.LengthX >= 2.0 && best.WidthY >= 2.0);
        }

        [Fact]
        public void FootingSizer_TargetsShearMomentAxisOnEdgeTension()
        {
            var sizer = new FootingSizer();
            // Fy = 100 kN at Df = 2.0 m creates Mx_base = 200 kN-m with Mx = 0, My = 0.
            // Sizer must widen WidthY (which increases Zx = Lx * Wy^2 / 6) rather than growing LengthX blindly.
            var reactions = new List<Reaction>
            {
                new() { Node = "C1", LoadCombination = "DL+WL", CombinationType = LoadCombinationType.Service, Fz = 400, Fy = 100 }
            };
            var baseFooting = new Footing
            {
                Id = "F2",
                ColumnLengthX = 0.4,
                ColumnWidthY = 0.4,
                IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 250,
                SoilDensity = 18,
                ConcreteDensity = 25,
                DepthOfFoundation = 2.0
            };

            var sized = sizer.SizeFooting(reactions, baseFooting, forceSquare: false);
            Assert.True(sized.WidthY > sized.LengthX, $"Expected WidthY ({sized.WidthY}) > LengthX ({sized.LengthX}) for Fy shear moment");
        }
    }
}
