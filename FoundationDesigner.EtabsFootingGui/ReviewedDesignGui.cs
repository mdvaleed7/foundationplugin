using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FoundationDesigner.Core.Models;
using FoundationDesigner.ETABS;
using Microsoft.Win32;
using R=FoundationDesigner.Core.Analysis.ReviewedRaftDesign;

namespace FoundationDesigner.EtabsFootingGui;

internal static class ReviewedDesignFiles
{
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web)
    {
        WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(JsonNamingPolicy.CamelCase,allowIntegerValues:false)}
    };
    internal sealed record Input(R.Request Request,string InputSha256,string ExactPath);
    internal sealed record Output(string InputSha256,string ReviewContext,R.Request ReviewedInput,R.Report Report);
    internal static Input Read(string filename)
    {
        string path=Path.GetFullPath(filename);
        using var f=File.OpenRead(path);
        if(f.Length is <2 or >1_048_576)throw new ArgumentException("Review JSON must be at most 1 MiB.");
        using var ms=new MemoryStream();f.CopyTo(ms);byte[] bytes=ms.ToArray();
        ReadOnlyMemory<byte> data=bytes;
        if(bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF)data=data[3..];
        using var doc=JsonDocument.Parse(data);
        Unique(doc.RootElement);
        var r=doc.RootElement.Deserialize<R.Request>(Json)??throw new ArgumentException("No review inputs.");
        return new(r,Convert.ToHexString(SHA256.HashData(bytes)),path);
    }
    private static void Unique(JsonElement e)
    {
        if(e.ValueKind==JsonValueKind.Object)
        {
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in e.EnumerateObject())
            {
                if(!keys.Add(p.Name))throw new ArgumentException("Duplicate review JSON property: "+p.Name);
                Unique(p.Value);
            }
        }
        else if(e.ValueKind==JsonValueKind.Array) foreach(var x in e.EnumerateArray())Unique(x);
    }
}

internal sealed partial class WorkflowWindow
{
    private readonly DataGrid designRows=new(){IsReadOnly=true,AutoGenerateColumns=false,Height=395,CanUserAddRows=false};
    private readonly TextBlock designInfo=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
    private readonly CheckBox showDesignCases=new(){Content="Show individual reviewed case checks"};
    private readonly ComboBox reviewConcreteGrade=new(){ItemsSource=RaftDesignInputs.ConcreteGrades,SelectedIndex=-1};
    private readonly ComboBox reviewRebarGrade=new(){ItemsSource=RaftDesignInputs.ReinforcementGrades,SelectedIndex=-1};
    private bool loadingReviewGrade;
    private ReviewedDesignFiles.Input? designInput;
    private ReviewedDesignFiles.Output? designOutput;
    private void AddDesignReviewTab()
    {
        var tab=Tab("5  Independent IS 456 review");
        Note(tab,"Offline review only. Load a reviewed input JSON with independently established concurrent demands, selected case roster, actual reinforcement, and service stress/strain where available. This does not read or replace SAFE design strips, cover/rebar settings or native output.");
        Button(tab,"Load reviewed design JSON",()=>
        {
            var dialog=new OpenFileDialog{Filter="Reviewed design data (*.json)|*.json",CheckFileExists=true};
            if(dialog.ShowDialog(this)!=true) return;
            InvalidateDesignReview();
            ApplyDesignReview(ReviewedDesignFiles.Read(dialog.FileName));
        });
        var grades=Row(tab);
        Labeled(grades,"Reviewed concrete grade",reviewConcreteGrade,230);
        Labeled(grades,"Reviewed uniform rebar grade (mixed: per-mat JSON)",reviewRebarGrade,310);
        reviewConcreteGrade.SelectionChanged+=(s,e)=>{if(!loadingReviewGrade)InvalidateDesignReview();};
        reviewRebarGrade.SelectionChanged+=(s,e)=>{if(!loadingReviewGrade)InvalidateDesignReview();};
        Note(tab,"Grade fields reflect the exact reviewed input. Selecting a different grade invalidates the report; supply new independently verified demand/strain and reinforcement JSON before rechecking. Never reuse native design or service strain after changing material.");
        tab.Children.Add(designInfo);
        foreach(var (head,name,w) in new[]{("Check","Check",140),("Section/face","Key",120),("Governing case","GoverningCase",130),
            ("Status","Status",176),("Demand","Demand",88),("Limit","Limit",88),("Unit","Unit",58),("Reason","Reason",330)})
            designRows.Columns.Add(new DataGridTextColumn{Header=head,Binding=new Binding(name){StringFormat=name is "Demand" or "Limit"?"G7":null},Width=w});
        showDesignCases.Click+=(s,e)=>{if(designOutput is { } current)
            designRows.ItemsSource=showDesignCases.IsChecked==true?current.Report.IndividualCaseChecks:current.Report.Results;};
        tab.Children.Add(showDesignCases);
        tab.Children.Add(designRows);
        Button(tab,"Export reviewed engineering report JSON",()=>
        {
            if(designInput is null||designOutput is null)throw new InvalidOperationException("Run the independent review first.");
            var fresh=ReviewedDesignFiles.Read(designInput.ExactPath);
            if(fresh.InputSha256!=designInput.InputSha256){InvalidateDesignReview();throw new InvalidOperationException("Reviewed file changed. Reload before export.");}
            var dlg=new SaveFileDialog{DefaultExt=".json",FileName="raft-independent-review",Filter="Engineering review (*.json)|*.json",OverwritePrompt=true};
            if(dlg.ShowDialog(this)==true)
            {
                if(string.Equals(Path.GetFullPath(dlg.FileName),designInput.ExactPath,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Choose a separate output file to protect the reviewed input.");
                File.WriteAllText(dlg.FileName,JsonSerializer.Serialize(designOutput,ReviewedDesignFiles.Json));
            }
        });
        Note(tab,"Overall design stays NOT CHECKED. Individual incomplete or failed checks remain visible in the JSON report even if no complete envelope can be issued.");
    }
    private void ApplyDesignReview(ReviewedDesignFiles.Input input)
    {
        string context="Offline user-reviewed demand data only; no native SAFE result or current footing identity inferred.";
        var r=input.Request;
        if(imported is not null)
        {
            var source=imported.Import.Reactions.Select(a=>(a.SourceDefinition.Name,
                a.SourceDefinition.Classification==LoadCombinationType.Service?"SLS":"ULS")).ToHashSet();
            if(r.Expected is null||r.Expected.Count!=source.Count||r.Expected.Any(c=>c is null||!source.Contains((c.Name,c.LimitState))))
                throw new InvalidOperationException("Reviewed design selections do not match the current imported ETABS case names/classes.");
            context="Roster matched current ETABS names/classes; reviewed demands remain external, NOT native SAFE code output.";
        }
        if(sized?.Selection is { } chosen&&selectedGeometry is { } geom)
        {
            if(r.Column is null||!NearMm(r.RaftXMM,chosen.LengthX)||!NearMm(r.RaftYMM,chosen.WidthY)||!NearMm(r.ThicknessMm,geom.ThicknessM)||
                !NearMm(r.Column.LengthMm,geom.ColumnX)||!NearMm(r.Column.WidthMm,geom.ColumnY)||
                !NearMm(0,geom.JointOffsetX)||!NearMm(0,geom.JointOffsetY))
                throw new InvalidOperationException("Reviewed design geometry does not match current sampled SLS size.");
            context+=" Dimensions match current size; this does not verify the source demand field.";
        }
        var report=R.Run(r); // validates full record structure before grade display
        loadingReviewGrade=true;
        try
        {
            reviewConcreteGrade.SelectedItem=RaftDesignInputs.ConcreteGrades.SingleOrDefault(g=>RaftDesignInputs.Fck(g)==r.FckMpa);
            var fys=r.Reinforcement?.Select(a=>a.Steel.FyMpa).Distinct().ToArray()??[];
            reviewRebarGrade.SelectedItem=fys.Length==1?RaftDesignInputs.ReinforcementGrades.SingleOrDefault(g=>RaftDesignInputs.Fy(g)==fys[0]):null;
        }
        finally{loadingReviewGrade=false;}
        designInput=input;
        designOutput=new(input.InputSha256,context,r,report);
        showDesignCases.IsChecked=false; designRows.ItemsSource=report.Results;
        designInfo.Text="Independent calculations; overall structural design NOT CHECKED.\n"+context+"\nReviewed JSON SHA-256: "+input.InputSha256;
        static bool NearMm(double mm,double m)=>double.IsFinite(mm)&&Math.Abs(mm-1000*m)<=.001;
    }
    internal void SmokeReviewedDesign(string json,string directory)
    {
        Directory.CreateDirectory(directory);
        ApplyDesignReview(ReviewedDesignFiles.Read(json));
        if(designOutput is null||designOutput.Report.OverallDesign!="NOT_CHECKED"||
            !designOutput.Report.Results.Any(x=>x.Check=="Annex F crack"&&x.Status=="ExceedsSectionalComparison"))
            throw new InvalidOperationException("Independent design UI did not present bounded results and holds.");
        tabs.SelectedIndex=4;
        surface.Measure(new Size(1160,790));surface.Arrange(new Rect(0,0,1160,790));surface.UpdateLayout();
        var img=new System.Windows.Media.Imaging.RenderTargetBitmap(1160,790,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        img.Render(surface);
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
        using(var f=File.Create(Path.Combine(directory,"independent-design-review.png")))png.Save(f);
        reviewConcreteGrade.SelectedItem="M35";
        if(designOutput is not null||designRows.ItemsSource is not null)throw new InvalidOperationException("Stale independent design result.");
        File.WriteAllText(Path.Combine(directory,"design-wpf-smoke.txt"),"PASS offline independent user-reviewed design input, result grid and stale-result invalidation. No CSI process was opened.");
    }
    private void InvalidateDesignReview()
    {
        designInput=null;designOutput=null;designRows.ItemsSource=null;
        designInfo.Text="No current independent review. Reload the reviewed input after geometry, sizing or ETABS selections change.";
    }
}
