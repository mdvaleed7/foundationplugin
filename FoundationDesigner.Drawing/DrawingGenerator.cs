using System.IO;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Selection;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace FoundationDesigner.Drawing
{
    public class DrawingGenerator
    {
        public void GeneratePlan(FoundationDecision decision, Footing footing, string outputPath)
        {
            DxfDocument doc = new DxfDocument();

            // Layers
            Layer footLayer = new Layer("Footing") { Color = AciColor.Cyan };
            Layer colLayer = new Layer("Column") { Color = AciColor.Magenta };
            Layer textLayer = new Layer("Text") { Color = AciColor.Yellow };

            // Footing outline (assuming footing centroid is at 0,0 for simplicity, and columns are relative)
            // In a real implementation, Footing would have actual X,Y coordinates.
            double hw = footing.WidthY / 2;
            double hl = footing.LengthX / 2;
            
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

            // Draw all columns in the cluster
            if (decision.Columns != null)
            {
                foreach (var col in decision.Columns)
                {
                    double cw = 0.2; // fallback
                    double cl = 0.2;
                    if (col.WidthY > 0) cw = col.WidthY / 2;
                    if (col.LengthX > 0) cl = col.LengthX / 2;

                    Polyline2D colPoly = new Polyline2D(new[]
                    {
                        new Vector2(col.X - cl, col.Y - cw),
                        new Vector2(col.X + cl, col.Y - cw),
                        new Vector2(col.X + cl, col.Y + cw),
                        new Vector2(col.X - cl, col.Y + cw),
                        new Vector2(col.X - cl, col.Y - cw)
                    });
                    colPoly.Layer = colLayer;
                    doc.Entities.Add(colPoly);
                }
            }

            // Text
            Text text = new Text($"Type: {decision.SelectedType} | Size: {footing.LengthX}x{footing.WidthY}x{footing.Thickness}", new Vector2(0, -hw - 0.5), 0.2);
            text.Layer = textLayer;
            text.Alignment = TextAlignment.TopCenter;
            doc.Entities.Add(text);

            doc.Save(outputPath);
        }
    }
}
