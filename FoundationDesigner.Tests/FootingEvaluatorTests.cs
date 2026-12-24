using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.FiniteElement;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Optimization;
using FoundationDesigner.Core.Selection;
using FoundationDesigner.Drawing;
using FoundationDesigner.ETABS;
using FoundationDesigner.Reporting;
using netDxf;
using netDxf.Entities;
using Xunit;

namespace FoundationDesigner.Tests
{
    public class FootingEvaluatorTests
    {
        [Theory]
        [InlineData(0.15, 20.0, 0.28)]
        [InlineData(0.25, 25.0, 0.36)]
        [InlineData(0.50, 30.0, 0.50)]
        public void CalculateTauC_MatchesIS456Table19WithinCodeRounding(double ptPercent, double fck, double expectedMpa)
        {
            double tc = FootingDesignEvaluator.CalculateTauC(ptPercent, fck);
            Assert.InRange(tc, expectedMpa - 0.02, expectedMpa + 0.02);
        }

        [Fact]
        public void Evaluate_ValidFooting_PassesAndReturnsExplicitChecksAndRebar()
        {
            var footing = new Footing
            {
                Id = "F-TEST",
                LengthX = 2.6,
                WidthY = 2.6,
                Thickness = 0.55,
                ColumnLengthX = 0.45,
                ColumnWidthY = 0.45,
                ConcreteGrade = 25,
                SteelGrade = 500,
                ClearCover = 0.05,
                IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 200,
                SoilDensity = 18,
                ConcreteDensity = 25,
                DepthOfFoundation = 1.5
            };
            var reactions = new List<Reaction>
            {
                new() { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 850, Fx = 10, Fy = 5, Mx = 25, My = 30 },
                new() { LoadCombination = "1.5(DL+LL)", CombinationType = LoadCombinationType.Ultimate, Fz = 1275, Fx = 15, Fy = 7.5, Mx = 37.5, My = 45 }
            };

            var eval = new FootingDesignEvaluator().Evaluate(footing, reactions, "UnitTest");

            Assert.Equal(CheckOutcome.Pass, eval.OverallOutcome);
            Assert.True(eval.MaxUtilization > 0 && eval.MaxUtilization <= 1.0);
            Assert.Contains("T", eval.RebarCalloutX);
            Assert.Contains("T", eval.RebarCalloutY);
            Assert.Contains(eval.Checks, c => c.Name.Contains("Punching") && c.Outcome == CheckOutcome.Pass);
            Assert.Contains(eval.Checks, c => c.Name.Contains("Service Bearing") && c.Outcome == CheckOutcome.Pass);
        }

        [Fact]
        public void Evaluate_MissingUltimateLoads_MarksStructuralChecksNotChecked()
        {
            var footing = new Footing
            {
                Id = "F-SVC-ONLY",
                LengthX = 2.5,
                WidthY = 2.5,
                Thickness = 0.5,
                ColumnLengthX = 0.4,
                ColumnWidthY = 0.4,
                ConcreteGrade = 25,
                SteelGrade = 500,
                ClearCover = 0.05,
                IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 200,
                SoilDensity = 18,
                DepthOfFoundation = 1.2
            };
            var reactions = new List<Reaction>
            {
                new() { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 600 }
            };

            var eval = new FootingDesignEvaluator().Evaluate(footing, reactions, "UnitTest");

            Assert.Equal(CheckOutcome.NotChecked, eval.OverallOutcome);
            Assert.Contains(eval.Checks, c => c.Outcome == CheckOutcome.NotChecked);
            Assert.Contains(eval.Checks, c => c.Name.Contains("Sliding") && c.Outcome == CheckOutcome.NotApplicable);
        }

        [Fact]
        public void WinklerBeamStrip_SatisfiesGlobalVerticalEquilibriumAndSymmetry()
        {
            var fe = new FEEngine();
            double[] loads = new double[17];
            loads[8] = 1000.0; // Central point load 1000 kN

            var res = fe.SolveWinklerBeamStrip(
                lengthM: 3.2,
                widthM: 2.0,
                thicknessM: 0.6,
                elasticModulusKpa: 25_000_000.0,
                soilSubgradeModulusKnPerM3: 20_000.0,
                nodalVerticalLoadsKn: loads);

            Assert.Equal(1000.0, res.TotalAppliedLoadKn, 6);
            Assert.True(res.EquilibriumErrorKn < 1e-6, $"Equilibrium error {res.EquilibriumErrorKn} kN exceeded tolerance.");
            // Symmetry around center node 8 (within 1e-9 m / 1e-6 kPa floating-point solver precision)
            Assert.True(Math.Abs(res.DisplacementsM[0] - res.DisplacementsM[16]) < 1e-9);
            Assert.True(Math.Abs(res.SoilPressuresKpa[2] - res.SoilPressuresKpa[14]) < 1e-6);
            Assert.True(res.DisplacementsM[8] > res.DisplacementsM[0]);
        }

        [Fact]
        public void SolvePlateOnElasticFoundation_ThrowsNotSupportedExplicitly()
        {
            var fe = new FEEngine();
            Assert.Throws<NotSupportedException>(() => fe.SolvePlateOnElasticFoundation(4, 20000, new double[] { 100, 100, 100, 100 }));
        }

        [Fact]
        public void AdvancedFootingOptimizer_CombinedFooting_EnclosesBothColumnsWithOverhang()
        {
            var c1 = new Column
            {
                Node = "C1", X = 0.0, Y = 0.0, LengthX = 0.4, WidthY = 0.4,
                Reactions = new List<Reaction> { new() { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 700 } }
            };
            var c2 = new Column
            {
                Node = "C2", X = 2.6, Y = 0.0, LengthX = 0.4, WidthY = 0.4,
                Reactions = new List<Reaction> { new() { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 700 } }
            };
            var template = new Footing
            {
                IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 200,
                SoilDensity = 18,
                ConcreteDensity = 25,
                DepthOfFoundation = 1.5
            };

            var combined = new AdvancedFootingOptimizer().OptimizeCombined(new List<Column> { c1, c2 }, template, 6500, 72);
            Assert.True(combined.LengthX >= 3.99, $"Expected LengthX >= 4.0m (span 2.6 + 0.4 + 2*0.5), got {combined.LengthX}");
            Assert.True(combined.WidthY >= 1.40);
        }

        [Fact]
        public void DrawingGenerator_CentersGlobalColumnInsideFootingOutline()
        {
            var footing = new Footing
            {
                Id = "F-DXF",
                LengthX = 2.4,
                WidthY = 2.4,
                Thickness = 0.5,
                ColumnLengthX = 0.4,
                ColumnWidthY = 0.4,
                ConcreteGrade = 25,
                SteelGrade = 500,
                ClearCover = 0.05,
                IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 200,
                SoilDensity = 18,
                DepthOfFoundation = 1.5
            };
            var decision = new FoundationDecision
            {
                SelectedType = FoundationType.Isolated,
                Columns = new List<Column>
                {
                    // Global ETABS coordinate far away from (0,0) — previously overflowed the footing!
                    new() { Node = "C15", X = 42.5, Y = 18.0, LengthX = 0.4, WidthY = 0.4 }
                }
            };

            string tempDxf = Path.Combine(Path.GetTempPath(), $"fd_test_{Guid.NewGuid():N}.dxf");
            try
            {
                new DrawingGenerator().GeneratePlan(decision, footing, tempDxf);
                var loaded = DxfDocument.Load(tempDxf);
                Assert.NotNull(loaded);

                var colPolys = loaded!.Entities.Polylines2D.Where(p => p.Layer.Name == "Column").ToList();
                Assert.Single(colPolys);
                foreach (var v in colPolys[0].Vertexes)
                {
                    Assert.InRange(v.Position.X, -footing.LengthX / 2.0, footing.LengthX / 2.0);
                    Assert.InRange(v.Position.Y, -footing.WidthY / 2.0, footing.WidthY / 2.0);
                }
            }
            finally
            {
                if (File.Exists(tempDxf)) File.Delete(tempDxf);
            }
        }

        [Fact]
        public void ReportGenerator_WritesValidPdfWithEvaluationResults()
        {
            var footing = new Footing
            {
                Id = "F-PDF",
                LengthX = 2.4,
                WidthY = 2.4,
                Thickness = 0.5,
                ColumnLengthX = 0.45,
                ColumnWidthY = 0.45,
                ConcreteGrade = 25,
                SteelGrade = 500,
                ClearCover = 0.05,
                IsGrossBearingCapacityConfirmed = true, GrossAllowableBearingCapacity = 200,
                SoilDensity = 18,
                DepthOfFoundation = 1.5
            };
            var reactions = new List<Reaction>
            {
                new() { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 800, Mx = 20, My = 20 },
                new() { LoadCombination = "1.5(DL+LL)", CombinationType = LoadCombinationType.Ultimate, Fz = 1200, Mx = 30, My = 30 }
            };
            var eval = new FootingDesignEvaluator().Evaluate(footing, reactions, "UnitTest");
            var decision = new FoundationDecision { SelectedType = FoundationType.Isolated, Justification = "Single isolated column." };

            string tempPdf = Path.Combine(Path.GetTempPath(), $"fd_test_{Guid.NewGuid():N}.pdf");
            try
            {
                new ReportGenerator().GenerateReport(footing, decision, tempPdf, eval);
                byte[] bytes = File.ReadAllBytes(tempPdf);
                Assert.True(bytes.Length > 2000);
                Assert.Equal((byte)'%', bytes[0]);
                Assert.Equal((byte)'P', bytes[1]);
                Assert.Equal((byte)'D', bytes[2]);
                Assert.Equal((byte)'F', bytes[3]);
            }
            finally
            {
                if (File.Exists(tempPdf)) File.Delete(tempPdf);
            }
        }

        [Fact]
        public void EtabsService_ExplicitlyFlagsOfflineDemoData()
        {
            var svc = new EtabsService();
            Assert.True(svc.IsDemoData);
            Assert.Contains("DEMO", svc.DataOrigin, StringComparison.OrdinalIgnoreCase);
        }
    }
}
