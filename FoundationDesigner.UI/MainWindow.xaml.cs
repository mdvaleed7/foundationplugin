using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using FoundationDesigner.Core.Calculations;
using FoundationDesigner.UI.ViewModels;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using TextBlock = System.Windows.Controls.TextBlock;

namespace FoundationDesigner.UI;

public partial class MainWindow : FluentWindow
{
    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.EvaluationUpdated += (_, _) => RenderEngineeringGraphics();
            }
            RenderEngineeringGraphics();
        };
    }

    private void OnThemeToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplicationThemeManager.Apply(ThemeToggle.IsChecked == true ? ApplicationTheme.Dark : ApplicationTheme.Light);
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderEngineeringGraphics();
    }

    private void OnExportDxfClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var dlg = new SaveFileDialog
        {
            Title = "Export Foundation Plan DXF",
            Filter = "AutoCAD DXF (*.dxf)|*.dxf",
            FileName = $"{vm.FootingId}_Plan.dxf"
        };
        if (dlg.ShowDialog() == true)
        {
            try { vm.ExportDxf(dlg.FileName); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "DXF Export Error", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    private void OnExportPdfClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var dlg = new SaveFileDialog
        {
            Title = "Export Foundation Calculation Report PDF",
            Filter = "PDF Document (*.pdf)|*.pdf",
            FileName = $"{vm.FootingId}_Report.pdf"
        };
        if (dlg.ShowDialog() == true)
        {
            try { vm.ExportPdf(dlg.FileName); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "PDF Export Error", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    private void RenderEngineeringGraphics()
    {
        EngineeringCanvas.Children.Clear();
        if (DataContext is not MainViewModel vm || vm.LatestEvaluation is null) return;

        double cw = EngineeringCanvas.ActualWidth;
        double ch = EngineeringCanvas.ActualHeight;
        if (cw < 200 || ch < 200) return;

        var eval = vm.LatestEvaluation;
        var f = eval.Footing;
        if (f.LengthX <= 0 || f.WidthY <= 0) return;

        // Left half: True-scale Footing Plan + Column + Punching Perimeter (c + d)
        double planAreaW = cw * 0.52;
        double planCenterX = planAreaW * 0.5;
        double planCenterY = ch * 0.5;
        double scale = Math.Min((planAreaW - 110) / f.LengthX, (ch - 110) / f.WidthY);
        scale = Math.Max(scale, 10);

        double fwPx = f.LengthX * scale;
        double fhPx = f.WidthY * scale;
        double fx0 = planCenterX - fwPx / 2.0;
        double fy0 = planCenterY - fhPx / 2.0;

        AddLabel("PLAN VIEW (To Scale)", 16, 12, 12, FontWeights.Bold, Brushes.DarkSlateGray);

        // Footing concrete outline
        var footRect = new Rectangle
        {
            Width = fwPx,
            Height = fhPx,
            Fill = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            Stroke = new SolidColorBrush(Color.FromRgb(30, 64, 175)),
            StrokeThickness = 2
        };
        Canvas.SetLeft(footRect, fx0);
        Canvas.SetTop(footRect, fy0);
        EngineeringCanvas.Children.Add(footRect);

        // Critical punching perimeter (c + d)
        double dEff = Math.Max(0.05, (eval.EffectiveDepthXMm + eval.EffectiveDepthYMm) / 2000.0);
        double pxM = Math.Min(f.LengthX, f.ColumnLengthX + dEff);
        double pyM = Math.Min(f.WidthY, f.ColumnWidthY + dEff);
        var punchRect = new Rectangle
        {
            Width = pxM * scale,
            Height = pyM * scale,
            Stroke = Brushes.ForestGreen,
            StrokeThickness = 1.6,
            StrokeDashArray = new DoubleCollection { 4, 3 }
        };
        Canvas.SetLeft(punchRect, planCenterX - (pxM * scale) / 2.0);
        Canvas.SetTop(punchRect, planCenterY - (pyM * scale) / 2.0);
        EngineeringCanvas.Children.Add(punchRect);

        // Column footprint
        double colW = Math.Max(0.1, f.ColumnLengthX) * scale;
        double colH = Math.Max(0.1, f.ColumnWidthY) * scale;
        var colRect = new Rectangle
        {
            Width = colW,
            Height = colH,
            Fill = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            Stroke = Brushes.Black,
            StrokeThickness = 1.5
        };
        Canvas.SetLeft(colRect, planCenterX - colW / 2.0);
        Canvas.SetTop(colRect, planCenterY - colH / 2.0);
        EngineeringCanvas.Children.Add(colRect);

        // Dimension labels
        AddLabel($"Lx = {f.LengthX:F2} m", planCenterX - 35, fy0 + fhPx + 10, 11, FontWeights.SemiBold, Brushes.Black);
        AddLabel($"Wy = {f.WidthY:F2} m", fx0 + fwPx + 8, planCenterY - 8, 11, FontWeights.SemiBold, Brushes.Black);
        AddLabel($"Punching (c+d): {pxM:F2}x{pyM:F2} m", 16, ch - 26, 10.5, FontWeights.Normal, Brushes.ForestGreen);

        // Right half: Linear Bearing Pressure Diagram vs SBC limit
        double rightX = planAreaW + 24;
        double rightW = cw - rightX - 24;
        if (rightW < 140) return;

        AddLabel($"SERVICE BEARING PRESSURE ({eval.GoverningServiceCase})", rightX, 12, 12, FontWeights.Bold, Brushes.DarkSlateGray);

        double baseLineY = ch * 0.44;
        double maxGraphH = ch * 0.36;
        double maxScaleP = Math.Max(Math.Max(eval.GoverningServiceMaxPressureKpa, f.GrossAllowableBearingCapacity) * 1.15, 50.0);

        // Footing section bar above bearing diagram
        double secH = Math.Clamp(f.Thickness * 45.0, 14, 34);
        var secRect = new Rectangle
        {
            Width = rightW,
            Height = secH,
            Fill = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            Stroke = Brushes.DimGray,
            StrokeThickness = 1.5
        };
        Canvas.SetLeft(secRect, rightX);
        Canvas.SetTop(secRect, baseLineY - secH);
        EngineeringCanvas.Children.Add(secRect);

        // Trapezoidal linear bearing pressure polygon
        double pMin = eval.GoverningServiceMinPressureKpa;
        double pMax = eval.GoverningServiceMaxPressureKpa;
        double yLeft = baseLineY + (Math.Max(0, pMin) / maxScaleP) * maxGraphH;
        double yRight = baseLineY + (Math.Max(0, pMax) / maxScaleP) * maxGraphH;
        bool safe = f.IsGrossBearingCapacityConfirmed && pMax <= f.GrossAllowableBearingCapacity && pMin >= 0;

        var pressurePoly = new Polygon
        {
            Fill = safe ? new SolidColorBrush(Color.FromArgb(90, 34, 197, 94)) : new SolidColorBrush(Color.FromArgb(90, 239, 68, 68)),
            Stroke = safe ? Brushes.ForestGreen : Brushes.Crimson,
            StrokeThickness = 2,
            Points = new PointCollection
            {
                new Point(rightX, baseLineY),
                new Point(rightX + rightW, baseLineY),
                new Point(rightX + rightW, yRight),
                new Point(rightX, yLeft)
            }
        };
        EngineeringCanvas.Children.Add(pressurePoly);

        // SBC limit dashed horizontal line
        double ySbc = baseLineY + (f.GrossAllowableBearingCapacity / maxScaleP) * maxGraphH;
        var sbcLine = new Line
        {
            X1 = rightX,
            Y1 = ySbc,
            X2 = rightX + rightW,
            Y2 = ySbc,
            Stroke = Brushes.DarkRed,
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 5, 3 }
        };
        EngineeringCanvas.Children.Add(sbcLine);

        AddLabel($"p_min = {pMin:F1} kPa", rightX, yLeft + 4, 10.5, FontWeights.SemiBold, pMin < 0 ? Brushes.Crimson : Brushes.Black);
        AddLabel($"p_max = {pMax:F1} kPa", rightX + rightW - 105, yRight + 4, 10.5, FontWeights.SemiBold, safe ? Brushes.DarkGreen : Brushes.Crimson);
        AddLabel($"SBC Limit = {f.GrossAllowableBearingCapacity:F1} kPa", rightX + 4, ySbc - 16, 10, FontWeights.SemiBold, Brushes.DarkRed);
    }

    private void AddLabel(string text, double x, double y, double size, FontWeight weight, Brush brush)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            Foreground = brush
        };
        Canvas.SetLeft(tb, x);
        Canvas.SetTop(tb, y);
        EngineeringCanvas.Children.Add(tb);
    }
}
