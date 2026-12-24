using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FoundationDesigner.Core.Analysis;
using Microsoft.Win32;

namespace FoundationDesigner.RaftGui;

public partial class MainWindow : Window
{
    private int revision;
    private RunData? completed;
    private record RunInput(FreeEdgeRaft.Input Model, RaftServiceScreen.Basis Basis, bool CompressionOnly);
    private record RunData(RunInput Input, FreeEdgeRaft.Result Analysis, RaftServiceScreen.Checks ServiceScreens);
    public record SampleRow(double X,double Y,double SettlementMm,double PressureKpa,double MxKnMPerM,double MyKnMPerM,double MxyKnMPerM);
    private static readonly JsonSerializerOptions JsonOptions=new()
    {
        WriteIndented=true, PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        Converters={new JsonStringEnumConverter()}
    };
    public MainWindow() => InitializeComponent();
    private void OnInputChanged(object sender,RoutedEventArgs e) => InvalidateResults();
    private void InvalidateResults()
    {
        revision++;
        completed=null;
        if (StatusLine is null || ResultTab is null || Table is null) return;
        if (ResultTab.IsSelected) InputTab.IsSelected=true;
        ResultTab.IsEnabled=false;
        Table.ItemsSource=null;
        StatusLine.Text="Inputs changed. Run again before viewing or exporting results.";
    }
    private void LoadFullExample(object sender,RoutedEventArgs e) => LoadExample(false);
    private void LoadHalfExample(object sender,RoutedEventArgs e) => LoadExample(true);
    private void LoadExample(bool half)
    {
        L.Text="6"; B.Text="4"; T.Text="0.2"; E.Text="25000000"; K.Text="20000"; Nu.Text=half?"0.2":"0";
        Contact.SelectedIndex=half?1:0; Combination.Text=half?"DEMO-SLS-HALF":"DEMO-SLS-STEP";
        Stage.SelectedIndex=1; PreCombined.IsChecked=true;
        Patches.Text=half?"0,3,-2,2,10,6.666666666666667,0":"-3,0,-2,2,40\n0,3,-2,2,50";
        BearingBasis.SelectedIndex=1; BearingLimit.Text="70"; SettlementLimit.Text="4";
        InvalidateResults();
    }
    private async void RunClicked(object sender,RoutedEventArgs e) => await AnalyzeAsync();
    private async Task AnalyzeAsync()
    {
        InvalidateResults();
        int current=revision;
        RunButton.IsEnabled=false;
        try
        {
            var model=ReadInputs();
            StatusLine.Text="Running analysis… Edits will invalidate this run.";
            var result=await Task.Run(()=>
            {
                var r=model.CompressionOnly ? FreeEdgeRaft.SolveCompressionOnlyCandidate(model.Model) : FreeEdgeRaft.Solve(model.Model);
                return new RunData(model,r,RaftServiceScreen.Evaluate(r,model.Basis));
            });
            if(revision!=current) return;
            completed=result;
            var a=result.Analysis;
            Summary.Text=FormattableString.Invariant($"{model.Basis.CombinationName} | {model.Basis.LimitState} | {(model.CompressionOnly?"Compression-only candidate":"Full contact")}\nApplied {a.AppliedKn:F3} kN; soil {a.SoilKn:F3} kN; center ({a.SoilCentreXM:F3}, {a.SoilCentreYM:F3}) m\nResiduals: vertical {a.VerticalResidualKn:G3} kN; Y/X first moments {a.YFirstMomentResidualKnM:G3}/{a.XFirstMomentResidualKnM:G3} kN·m. Order {a.PolynomialDegree}, change {a.OrderRelativeDifference:P2}; quadrature contact area {a.ContactAreaM2:F3} m².");
            ScreenSummary.Text=$"Bearing: {Describe(result.ServiceScreens.Bearing)}\nSettlement: {Describe(result.ServiceScreens.Settlement)}";
            Table.ItemsSource=a.Samples.Select(s=>new SampleRow(s.X,s.Y,s.DownM*1000,s.PressureKpa,s.MxKnMPerM,s.MyKnMPerM,s.MxyKnMPerM)).ToList();
            ResultTab.IsEnabled=true;
            ResultTab.IsSelected=true;
            StatusLine.Text="Bounded analysis computed. Engineering design remains NOT CHECKED.";
        }
        catch(ArgumentException ex)
        {
            if(revision==current) StatusLine.Text=$"INVALID INPUT: {ex.Message}";
        }
        catch(InvalidOperationException ex)
        {
            if(revision==current) StatusLine.Text=$"ANALYSIS NOT CHECKED: {ex.Message}";
        }
        finally { RunButton.IsEnabled=true; }
    }
    private static string Describe(RaftServiceScreen.Check value)
    {
        string label=value.Status switch
        {
            RaftServiceScreen.Status.WithinComputedFieldBound=>"WITHIN COMPUTED BOUND (screen only)",
            RaftServiceScreen.Status.ExceedsAtSample=>"EXCEEDS AT SAMPLE",
            RaftServiceScreen.Status.Inconclusive=>"INCONCLUSIVE",
            _=>"NOT CHECKED"
        };
        bool metres=value.Unit=="m";
        string Metric(double? n)=>n.HasValue?((n.Value*(metres?1000:1)).ToString("G6", CultureInfo.InvariantCulture)):"n/a";
        var metrics=value.ProvidedLimit.HasValue
            ? $" Sample {Metric(value.SampleMaximum)}, field bound {Metric(value.ComputedFieldUpper)}, limit {Metric(value.ProvidedLimit)} {(metres?"mm":value.Unit)}." : "";
        return $"{label}. {value.Reason}{metrics}";
    }

    private RunInput ReadInputs()
    {
        if(string.IsNullOrWhiteSpace(Combination.Text)||Stage.SelectedIndex is not (1 or 2)||PreCombined.IsChecked!=true)
            throw new ArgumentException("Name the combination, select SLS or ULS and confirm the patch pressures are already combined.");
        if(Contact.SelectedIndex is not (0 or 1)) throw new ArgumentException("Select a contact mode.");
        var rows=Patches.Text.Split(new[]{"\r\n","\n"},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(rows.Length is <1 or >64) throw new ArgumentException("Use one to 64 nonempty pressure-patch rows.");
        var patches=new List<FreeEdgeRaft.Patch>();
        for(int i=0;i<rows.Length;i++)
        {
            string[] fields=rows[i].Split(',',StringSplitOptions.TrimEntries);
            if(fields.Length is not (5 or 7)) throw new ArgumentException($"Patch row {i+1}: expected five or seven CSV fields.");
            var v=fields.Select(q=>Number(q,$"patch row {i+1}")).ToArray();
            patches.Add(new(v[0],v[1],v[2],v[3],v[4],v.Length==7?v[5]:0,v.Length==7?v[6]:0));
        }
        var input=new FreeEdgeRaft.Input(Number(L.Text,"length"),Number(B.Text,"width"),Number(T.Text,"thickness"),
            Number(E.Text,"elastic modulus"),Number(Nu.Text,"Poisson ratio"),Number(K.Text,"vertical stiffness"),patches.AsReadOnly());
        var basis=new RaftServiceScreen.Basis(Combination.Text.Trim(),Stage.SelectedIndex==1?RaftServiceScreen.Stage.Service:RaftServiceScreen.Stage.Ultimate,
            (RaftServiceScreen.BearingBasis)BearingBasis.SelectedIndex,Optional(BearingLimit.Text,"allowable bearing"),
            Optional(SettlementLimit.Text,"allowable settlement")/1000);
        return new RunInput(input,basis,Contact.SelectedIndex==1);
    }
    private static double Number(string text,string label)
    {
        if(!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double result)||!double.IsFinite(result))
            throw new ArgumentException($"{label} is not a finite number. Use a decimal point.");
        return result;
    }
    private static double? Optional(string text,string label)
    {
        if(string.IsNullOrWhiteSpace(text)) return null;
        double v=Number(text,label);
        if(v<=0) throw new ArgumentException($"{label} must be positive when supplied.");
        return v;
    }
    private void ExportJson(object sender,RoutedEventArgs e) => ExportInteractive(true);
    private void ExportCsv(object sender,RoutedEventArgs e) => ExportInteractive(false);
    private void ExportInteractive(bool asJson)
    {
        if(completed is null) return;
        var dlg=new SaveFileDialog{AddExtension=true,OverwritePrompt=true,DefaultExt=asJson?".json":".csv",
            Filter=asJson?"JSON (*.json)|*.json":"CSV (*.csv)|*.csv",FileName="raft-analysis"};
        if(dlg.ShowDialog(this)!=true || completed is null) return;
        try
        {
            Export(dlg.FileName,asJson);
            StatusLine.Text="Analysis export saved. Design remains NOT CHECKED.";
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            StatusLine.Text="Could not save that export. Choose a writable file.";
        }
    }
    private void Export(string path,bool json)
    {
        var data=completed ?? throw new InvalidOperationException("No current result; rerun after input changes.");
        if (json)
            File.WriteAllText(path,JsonSerializer.Serialize(new {
                schemaVersion=1, status="BOUNDED_ANALYSIS_COMPUTED", designStatus="NOT_CHECKED", data
            },JsonOptions));
        else
        {
            static string N(double d)=>d.ToString("G17",CultureInfo.InvariantCulture);
            var lines=new[]{"x_m,y_m,down_mm,soil_kPa,mx_kNm_per_m,my_kNm_per_m,mxy_kNm_per_m,design_status"}
                .Concat(data.Analysis.Samples.Select(v=>string.Join(",",N(v.X),N(v.Y),N(v.DownM*1000),N(v.PressureKpa),
                    N(v.MxKnMPerM),N(v.MyKnMPerM),N(v.MxyKnMPerM),"NOT_CHECKED")));
            File.WriteAllLines(path,lines);
        }
    }

    public async Task SmokeRenderAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        LoadExample(false);
        Capture(Path.Combine(directory,"raft-input.png"));
        await AnalyzeAsync();
        if(completed is null || Math.Abs(completed.Analysis.SoilKn-1080)>1e-6 || completed.Analysis.Samples.Count!=169)
            throw new InvalidOperationException("GUI step-load run failed.");
        Export(Path.Combine(directory,"step-result.json"),true);
        Export(Path.Combine(directory,"step-samples.csv"),false);
        Capture(Path.Combine(directory,"raft-results.png"));
        L.Text="7";
        if(completed is not null||ResultTab.IsEnabled||Table.ItemsSource is not null)
            throw new InvalidOperationException("GUI retained stale data after edits.");
        LoadExample(true);
        await AnalyzeAsync();
        if(completed is null || Math.Abs(completed.Analysis.SoilKn-120)>1e-6 || Math.Abs(completed.Analysis.ContactAreaM2-12)>1e-8)
            throw new InvalidOperationException("GUI half-contact run failed.");
        Export(Path.Combine(directory,"half-result.json"),true);
        Stage.SelectedIndex=2;
        await AnalyzeAsync();
        if(completed is null || completed.ServiceScreens.Bearing.Status!=RaftServiceScreen.Status.NotChecked ||
            completed.ServiceScreens.Settlement.Status!=RaftServiceScreen.Status.NotChecked)
            throw new InvalidOperationException("GUI screened ULS as a service case.");
        K.Text="";
        await AnalyzeAsync();
        if(completed is not null||ResultTab.IsEnabled||!StatusLine.Text.StartsWith("INVALID INPUT:",StringComparison.Ordinal))
            throw new InvalidOperationException("GUI did not reject invalid stiffness input.");
        File.WriteAllText(Path.Combine(directory,"smoke.txt"),"PASS offscreen WPF layout/render, signed step and compression-only solves, JSON/CSV exports, stale input invalidation, ULS not checked, missing stiffness rejected.");
    }
    private void Capture(string path)
    {
        Surface.Measure(new Size(1180,790));
        Surface.Arrange(new Rect(0,0,1180,790));
        Surface.UpdateLayout();
        var image=new RenderTargetBitmap(1180,790,96,96,PixelFormats.Pbgra32);
        image.Render(Surface);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var file=File.Create(path);
        png.Save(file);
    }
}
