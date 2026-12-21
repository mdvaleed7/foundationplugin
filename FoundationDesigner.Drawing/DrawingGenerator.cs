using System;
using System.Linq;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Selection;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace FoundationDesigner.Drawing
{
    public class DrawingGenerator
    {
        public void GeneratePlan(
            FoundationDecision decision,
            Footing footing,
            string outputPath,
            FootingEvaluationResult? evaluation = null)
        {
            if (footing.LengthX <= 0 || footing.WidthY <= 0)
                throw new ArgumentException("Footing dimensions must be strictly positive.");

            DxfDocument doc = new DxfDocument();

            Layer footLayer = new Layer("Footing") { Color = AciColor.Cyan };
            Layer colLayer = new Layer("Column") { Color = AciColor.Magenta };
            Layer critLayer = new Layer("CriticalSection") { Color = AciColor.Green };
            Layer dimLayer = new Layer("Dimensions") { Color = AciColor.Yellow };
            Layer textLayer = new Layer("Text") { Color = AciColor.Default };

            double hw = footing.WidthY / 2.0;
            double hl = footing.LengthX / 2.0;

            // Footing outline centered at local (0, 0)
            Polyline2D footPoly = new Polyline2D(new[]
            {
                new Vector2(-hl, -hw),
                new Vector2(hl, -hw),
                new Vector2(hl, hw),
                new Vector2(-hl, hw),
                new Vector2(-hl, -hw)
            });
            footPoly.Layer = footLayer;
            doc.Entities.Add(footPoly);

            // Compute cluster centroid so columns with global coordinates (X, Y) are positioned
            // accurately relative to the footing centroid instead of overflowing outside the base.
            if (decision?.Columns != null && decision.Columns.Count > 0)
            {
                double cx = decision.Columns.Average(c => c.X);
                double cy = decision.Columns.Average(c => c.Y);

                foreach (var col in decision.Columns)
                {
                    double rx = col.X - cx;
                    double ry = col.Y - cy;
                    double cl = (col.LengthX > 0 ? col.LengthX : Math.Max(footing.ColumnLengthX, 0.3)) / 2.0;
                    double cw = (col.WidthY > 0 ? col.WidthY : Math.Max(footing.ColumnWidthY, 0.3)) / 2.0;

                    Polyline2D colPoly = new Polyline2D(new[]
                    {
                        new Vector2(rx - cl, ry - cw),
                        new Vector2(rx + cl, ry - cw),
                        new Vector2(rx + cl, ry + cw),
                        new Vector2(rx - cl, ry + cw),
                        new Vector2(rx - cl, ry - cw)
                    });
                    colPoly.Layer = colLayer;
                    doc.Entities.Add(colPoly);

                    // Critical punching perimeter (c + d) for isolated column
                    double dEff = Math.Max(0.05, footing.Thickness - footing.ClearCover - 0.016);
                    if (decision.Columns.Count == 1 && (cl + dEff / 2.0) < hl && (cw + dEff / 2.0) < hw)
                    {
                        double px = cl + dEff / 2.0;
                        double py = cw + dEff / 2.0;
                        Polyline2D punchPoly = new Polyline2D(new[]
                        {
                            new Vector2(rx - px, ry - py),
                            new Vector2(rx + px, ry - py),
                            new Vector2(rx + px, ry + py),
                            new Vector2(rx - px, ry + py),
                            new Vector2(rx - px, ry - py)
                        });
                        punchPoly.Layer = critLayer;
                        doc.Entities.Add(punchPoly);
                    }
                }
            }

            // Plan dimension witness lines & callouts (metres)
            var dimLineX = new Line(new Vector2(-hl, -hw - 0.25), new Vector2(hl, -hw - 0.25)) { Layer = dimLayer };
            var dimLineY = new Line(new Vector2(hl + 0.25, -hw), new Vector2(hl + 0.25, hw)) { Layer = dimLayer };
            doc.Entities.Add(dimLineX);
            doc.Entities.Add(dimLineY);

            var dimTextX = new Text($"Lx = {footing.LengthX:F2} m", new Vector2(0, -hw - 0.35), 0.14)
            {
                Layer = dimLayer,
                Alignment = TextAlignment.TopCenter
            };
            var dimTextY = new Text($"Wy = {footing.WidthY:F2} m", new Vector2(hl + 0.35, 0), 0.14)
            {
                Layer = dimLayer,
                Alignment = TextAlignment.MiddleLeft
            };
            doc.Entities.Add(dimTextX);
            doc.Entities.Add(dimTextY);

            string typeStr = decision != null ? decision.SelectedType.ToString() : "Isolated";
            string titleLine = $"Footing {footing.Id} | Type: {typeStr} | Size: {footing.LengthX:F2} x {footing.WidthY:F2} x {footing.Thickness:F2} m | M{footing.ConcreteGrade:F0}/Fe{footing.SteelGrade:F0}";
            doc.Entities.Add(new Text(titleLine, new Vector2(0, -hw - 0.70), 0.14)
            {
                Layer = textLayer,
                Alignment = TextAlignment.TopCenter
            });

            if (evaluation != null)
            {
                string barLine = $"Bottom Mat: X = {evaluation.RebarCalloutX} | Y = {evaluation.RebarCalloutY} | Status: {evaluation.OverallOutcome.ToString().ToUpperInvariant()} (Max UR {evaluation.MaxUtilization:F2})";
                doc.Entities.Add(new Text(barLine, new Vector2(0, -hw - 0.98), 0.12)
                {
                    Layer = textLayer,
                    Alignment = TextAlignment.TopCenter
                });
            }

            doc.Save(outputPath);
        }
    }
}
