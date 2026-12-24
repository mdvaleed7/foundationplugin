using System;
using System.Collections.Generic;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Selection;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FoundationDesigner.Reporting
{
    public class ReportGenerator
    {
        public ReportGenerator()
        {
            QuestPDF.Settings.License = LicenseType.Community;
        }

        public void GenerateReport(
            Footing footing,
            FoundationDecision decision,
            string outputPath,
            FootingEvaluationResult? evaluation = null)
        {
            var eval = evaluation ?? new FootingDesignEvaluator().Evaluate(footing, new List<Reaction>(), "No reactions supplied");

            var document = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(1.6f, Unit.Centimetre);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(9.5f));

                    page.Header().Element(c => ComposeHeader(c, eval));
                    page.Content().Element(c => ComposeContent(c, footing, decision, eval));
                    page.Footer().Row(row =>
                    {
                        row.RelativeItem().Text($"Generated UTC: {eval.EvaluatedUtc:yyyy-MM-dd HH:mm} | Origin: {eval.DataOrigin}").FontSize(8).FontColor(Colors.Grey.Darken1);
                        row.ConstantItem(80).AlignRight().Text(x =>
                        {
                            x.Span("Page ").FontSize(8);
                            x.CurrentPageNumber().FontSize(8);
                            x.Span(" / ").FontSize(8);
                            x.TotalPages().FontSize(8);
                        });
                    });
                });
            });

            document.GeneratePdf(outputPath);
        }

        private static void ComposeHeader(IContainer container, FootingEvaluationResult eval)
        {
            string badgeColor = eval.OverallOutcome switch
            {
                CheckOutcome.Pass => Colors.Green.Darken2,
                CheckOutcome.Fail => Colors.Red.Darken2,
                _ => Colors.Orange.Darken2
            };

            container.BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingBottom(8).Row(row =>
            {
                row.RelativeItem().Column(column =>
                {
                    column.Item().Text("Foundation Design Calculation Report").FontSize(17).SemiBold().FontColor(Colors.Blue.Darken3);
                    column.Item().Text($"Design Basis: {eval.DesignStandard} | Footing ID: {eval.Footing.Id}").FontSize(10).FontColor(Colors.Grey.Darken2);
                });
                row.ConstantItem(130).AlignRight().AlignMiddle().Border(1).BorderColor(badgeColor).Padding(4).Column(c =>
                {
                    c.Item().AlignCenter().Text($"STATUS: {eval.OverallOutcome.ToString().ToUpperInvariant()}").FontSize(10).Bold().FontColor(badgeColor);
                    c.Item().AlignCenter().Text($"Max UR: {eval.MaxUtilization:F2}").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                });
            });
        }

        private static void ComposeContent(IContainer container, Footing footing, FoundationDecision decision, FootingEvaluationResult eval)
        {
            container.PaddingVertical(10).Column(column =>
            {
                column.Spacing(12);

                column.Item().Text("1. Foundation System Selection & Input Basis").FontSize(12).SemiBold().FontColor(Colors.Blue.Darken2);
                string decisionText = decision != null
                    ? $"Selected Type: {decision.SelectedType} — {decision.Justification}\nData Origin: {eval.DataOrigin}"
                    : $"Selected Type: Isolated (default) | Data Origin: {eval.DataOrigin}";
                column.Item().Text(decisionText).FontSize(9.5f).FontColor(Colors.Grey.Darken3);

                column.Item().Text("2. Geometry, Soil & Material Parameters").FontSize(12).SemiBold().FontColor(Colors.Blue.Darken2);
                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn();
                        cols.RelativeColumn();
                        cols.RelativeColumn();
                        cols.RelativeColumn();
                    });

                    static void Pair(TableDescriptor t, string k1, string v1, string k2, string v2)
                    {
                        t.Cell().Padding(3).Text(k1).SemiBold();
                        t.Cell().Padding(3).Text(v1);
                        t.Cell().Padding(3).Text(k2).SemiBold();
                        t.Cell().Padding(3).Text(v2);
                    }

                    Pair(table, "Length (Lx)", $"{footing.LengthX:F2} m", "Concrete Grade", $"M{footing.ConcreteGrade:F0} (fck = {footing.ConcreteGrade:F0} MPa)");
                    Pair(table, "Width (Wy)", $"{footing.WidthY:F2} m", "Steel Grade", $"Fe{footing.SteelGrade:F0} (fy = {footing.SteelGrade:F0} MPa)");
                    Pair(table, "Thickness (D)", $"{footing.Thickness:F2} m (dX={eval.EffectiveDepthXMm:F0}, dY={eval.EffectiveDepthYMm:F0} mm)", "Clear Cover", $"{footing.ClearCover * 1000:F0} mm");
                    Pair(table, "Column Size", $"{footing.ColumnLengthX:F2} m x {footing.ColumnWidthY:F2} m", "Gross allowable SBC", footing.IsGrossBearingCapacityConfirmed ? $"{footing.GrossAllowableBearingCapacity:F1} kPa (confirmed)" : "NOT CONFIRMED");
                    Pair(table, "Foundation Depth", $"{footing.DepthOfFoundation:F2} m", "Soil / Conc. Density", $"{footing.SoilDensity:F1} / {footing.ConcreteDensity:F1} kN/m³");
                    Pair(table, "Concrete Volume", $"{eval.ConcreteVolumeM3:F2} m³", "Est. Rebar Mass", $"{eval.EstimatedSteelKg:F1} kg");
                });

                column.Item().Text("3. Verification Checks & Utilization Summary").FontSize(12).SemiBold().FontColor(Colors.Blue.Darken2);
                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(2.4f);
                        cols.RelativeColumn(1.5f);
                        cols.RelativeColumn(1.2f);
                        cols.RelativeColumn(1.3f);
                        cols.RelativeColumn(1.3f);
                        cols.RelativeColumn(0.8f);
                        cols.RelativeColumn(1.0f);
                    });

                    table.Header(h =>
                    {
                        foreach (string title in new[] { "Check", "Clause", "Case", "Demand", "Capacity", "UR", "Result" })
                            h.Cell().Background(Colors.Blue.Darken3).Padding(4).Text(title).FontColor(Colors.White).SemiBold().FontSize(8.5f);
                    });

                    foreach (var chk in eval.Checks)
                    {
                        string color = chk.Outcome switch
                        {
                            CheckOutcome.Pass => Colors.Green.Darken2,
                            CheckOutcome.Fail => Colors.Red.Darken2,
                            CheckOutcome.NotApplicable => Colors.Grey.Darken1,
                            _ => Colors.Orange.Darken2
                        };
                        string statusText = chk.Outcome switch
                        {
                            CheckOutcome.Pass => "PASS",
                            CheckOutcome.Fail => "FAIL",
                            CheckOutcome.NotApplicable => "N/A",
                            _ => "NOT CHECKED"
                        };

                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(chk.Name).FontSize(8.5f);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(chk.Clause).FontSize(8f);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(chk.LoadCase).FontSize(8f);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(chk.DemandDisplay).FontSize(8.5f);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(chk.CapacityDisplay).FontSize(8.5f);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(chk.Outcome is CheckOutcome.Pass or CheckOutcome.Fail ? $"{chk.Utilization:F2}" : "—").FontSize(8.5f);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(statusText).Bold().FontColor(color).FontSize(8.5f);
                    }
                });

                column.Item().Text("4. Reinforcement Summary").FontSize(12).SemiBold().FontColor(Colors.Blue.Darken2);
                column.Item().Text(
                    $"• Bottom X-Direction (parallel to Lx = {footing.LengthX:F2} m): Mu = {eval.GoverningMomentXKnM:F1} kN-m | Ast,req = {eval.RequiredAstXMm2:F0} mm² | Provided: {eval.RebarCalloutX} ({eval.ProvidedAstXMm2:F0} mm²)\n" +
                    $"• Bottom Y-Direction (parallel to Wy = {footing.WidthY:F2} m): Mu = {eval.GoverningMomentYKnM:F1} kN-m | Ast,req = {eval.RequiredAstYMm2:F0} mm² | Provided: {eval.RebarCalloutY} ({eval.ProvidedAstYMm2:F0} mm²)\n" +
                    $"• Governing Service Bearing Pressure ({eval.GoverningServiceCase}): p_min = {eval.GoverningServiceMinPressureKpa:F1} kPa, p_avg = {eval.GoverningServiceAvgPressureKpa:F1} kPa, p_max = {eval.GoverningServiceMaxPressureKpa:F1} kPa (SBC = {footing.GrossAllowableBearingCapacity:F1} kPa)."
                ).FontSize(9f);

                if (eval.Warnings.Count > 0)
                {
                    column.Item().Text("5. Engineering Warnings").FontSize(12).SemiBold().FontColor(Colors.Red.Darken2);
                    foreach (var w in eval.Warnings)
                        column.Item().Text($"• {w}").FontSize(9f).FontColor(Colors.Red.Darken2);
                }

                column.Item().Text($"{(eval.Warnings.Count > 0 ? "6" : "5")}. Assumptions & Scope Limitations").FontSize(12).SemiBold().FontColor(Colors.Blue.Darken2);
                foreach (var lim in eval.Limitations)
                    column.Item().Text($"• {lim}").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                column.Item().Text("This calculation sheet is an engineering design aid; final review and sign-off remain the responsibility of the qualified Structural Engineer of Record.").Italic().FontSize(8.5f);
            });
        }
    }
}
