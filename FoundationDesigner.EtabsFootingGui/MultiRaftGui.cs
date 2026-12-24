using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using FoundationDesigner.ETABS;

namespace FoundationDesigner.EtabsFootingGui;

public sealed class RaftReferenceRow { public string Joint {get;} public double SourceX {get;} public double SourceY {get;} public double ReferenceX {get;set;} public double ReferenceY {get;set;} public string Evidence {get;set;} public RaftReferenceRow(EtabsJointLocation j,MultiRaftHandoff.SupportFootprint f){Joint=j.JointId;SourceX=j.GlobalXM;SourceY=j.GlobalYM;ReferenceX=f.ReferenceX??SourceX;ReferenceY=f.ReferenceY??SourceY;Evidence=f.ReviewedReferenceEvidence??"";} }
internal sealed partial class WorkflowWindow
{
    private readonly ComboBox concreteGrade=new(){ItemsSource=RaftDesignInputs.ConcreteGrades,SelectedIndex=-1};
    private readonly ComboBox reinforcementGrade=new(){ItemsSource=RaftDesignInputs.ReinforcementGrades,SelectedIndex=-1};
    private readonly TextBox concreteE=new(),steelE=new(),steelFu=new(),steelAlpha=new(),gradeEvidence=new();
    private readonly TextBlock gradeSummary=new(){TextWrapping=TextWrapping.Wrap};
    private readonly DataGrid stripGrid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=255};
    private readonly DataGrid multiCases=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=170};
    private readonly DataGrid shearGrid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=250};
    private readonly DataGrid punchingGrid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=180};
    private MultiRaftShear.Layout? shearLayout;
    private readonly DataGrid shearResults=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=180};
    private sealed record ReviewedShear(string CutId,MultiRaftShear.Demand Demand,FoundationDesigner.Core.Analysis.Is456RaftSectionChecks.OneWayReference Reference);
    private ColumnLoadPreview.ColumnSource? columnRead;
    private ColumnLoadPreview.Result? loadPreview;
    private MultiRaftSizingPreview.Search? sizingPreview;
    private readonly TextBox minLength=new(),maxLength=new(),minWidth=new(),maxWidth=new(),sizeStep=new(),settlementLimit=new();
    private readonly DataGrid sizingGrid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=220};
    private readonly TextBlock sizingStatus=new(){TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox footprintBasis=new(){ItemsSource=new[]{"ManualReviewed","AutomaticETABS"},SelectedIndex=0};
    private readonly ComboBox loadType=new(){ItemsSource=Enum.GetValues<ColumnLoadPreview.LoadMethod>(),SelectedItem=ColumnLoadPreview.LoadMethod.PointForceAndMoment};
    private readonly ComboBox stiffType=new(){ItemsSource=Enum.GetValues<ColumnLoadPreview.StiffZone>(),SelectedItem=ColumnLoadPreview.StiffZone.None};
    private readonly TextBox transferEvidence=new(),columnPid=new();
    private RaftReferenceRow[] referenceRows=[];
    private readonly DataGrid referenceGrid=new(){AutoGenerateColumns=true,CanUserAddRows=false,CanUserDeleteRows=false,Height=150};
    private readonly DataGrid columnGrid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=150};
    private readonly DataGrid loadGrid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=150};
    private readonly TextBlock loadStatus=new(){TextWrapping=TextWrapping.Wrap};
    private MultiRaftHandoff.Request? multiOriginal;
    private MultiRaftHandoff.Plan? multiPlan;
    private bool loadingGrades;
    private static readonly JsonSerializerOptions MultiJson=new(JsonSerializerDefaults.Web)
    {WriteIndented=true,RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};

    private void AddMultiRaftTab()
    {
        var tab=Tab("6  Multi-raft strips & grades");
        Note(tab,"Offline model-definition preview. Load an explicitly reviewed multi-support request created from read-only ETABS source data. A runs along X, B along Y, nominal 1 m non-overlapping bands with clipped edge. No SAFE run or structural design in this tab.");
        Button(tab,"Load reviewed multi-support JSON",()=>
        {
            var file=new OpenFileDialog{Filter="Reviewed multi-raft data (*.json)|*.json",CheckFileExists=true};
            if(file.ShowDialog(this)==true)LoadMultiRequest(file.FileName);
        });
        var row=Row(tab);
        Labeled(row,"Concrete grade (nominal fck MPa)",concreteGrade,220);
        Labeled(row,"Concrete elastic E (kPa)",concreteE,200);
        Labeled(row,"Reinforcement grade (nominal fy MPa)",reinforcementGrade,240);
        Labeled(row,"Explicit rebar fu (MPa)",steelFu,170);
        var row2=Row(tab);
        Labeled(row2,"Explicit rebar Es (MPa)",steelE,185);
        Labeled(row2,"Steel thermal coefficient / C",steelAlpha,200);
        Labeled(row2,"Reviewed material/grade evidence",gradeEvidence,420);
        foreach(var f in new[]{concreteE,steelFu,steelE,steelAlpha,gradeEvidence}) f.TextChanged+=(s,e)=>InvalidateMulti();
        concreteGrade.SelectionChanged+=(s,e)=>{if(!loadingGrades){concreteE.Clear();gradeEvidence.Clear();InvalidateMulti();}};
        reinforcementGrade.SelectionChanged+=(s,e)=>{if(!loadingGrades){steelFu.Clear();steelE.Clear();gradeEvidence.Clear();InvalidateMulti();}};
        Button(tab,"Recalculate strip and grade plan",BuildMultiPreview);
        tab.Children.Add(gradeSummary);tab.Children.Add(stripGrid);tab.Children.Add(multiCases);
        Button(tab,"Export original finite-patch-only model definition",()=>
        {
            if(multiPlan is null)throw new InvalidOperationException("Recalculate current inputs before export.");
            if(loadType.SelectedItem is ColumnLoadPreview.LoadMethod.PointForceAndMoment||stiffType.SelectedItem is ColumnLoadPreview.StiffZone.NativeStiffAreaPendingQualification)
                throw new InvalidOperationException("Point/stiff preview cannot export an original finite-patch request; change mode explicitly.");
            var file=new SaveFileDialog{DefaultExt=".json",FileName="multi-raft-model-definition",Filter="Manifest (*.json)|*.json",OverwritePrompt=true};
            if(file.ShowDialog(this)==true)
            {
                using var output=new FileStream(file.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                JsonSerializer.Serialize(output,multiPlan.Request,MultiJson);
            }
        });
        Note(tab,"Strength and crack-width: NOT CHECKED for multi-column raft. Created rebar material and strip geometry are not placed reinforcement. The independent IS 456 tab accepts separately reviewed concurrent demands, actual bar layers and strains for its stated single interior support scope; it is not a native multi-raft design result.");
        Note(tab,"Shear extraction geometry: load a separately reviewed actual X/Y top/bottom bar-layer JSON. All cut and perimeter rows remain NOT CHECKED until coincident native ULS result extraction and independent validation.");
        Button(tab,"Load reviewed reinforcement geometry and plan shear cuts",()=>
        {
            shearLayout=null;shearResults.ItemsSource=null;shearGrid.ItemsSource=null;punchingGrid.ItemsSource=null;
            if(multiPlan is null)throw new InvalidOperationException("Recalculate current model definition first.");
            var file=new OpenFileDialog{Filter="Reviewed reinforcement geometry (*.json)|*.json",CheckFileExists=true};
            if(file.ShowDialog(this)!=true)return;
            if(new FileInfo(file.FileName).Length>1000000)throw new ArgumentException("Excessive geometry input.");
            using var doc=JsonDocument.Parse(File.ReadAllBytes(file.FileName));Unique(doc.RootElement);
            var layout=doc.RootElement.Deserialize<MultiRaftShear.Layout>(MultiJson)??throw new ArgumentException("Missing reviewed geometry.");
            var q=MultiRaftShear.Create(multiPlan,layout);shearLayout=layout;shearGrid.ItemsSource=q.Cuts;punchingGrid.ItemsSource=q.Punching;
        });
        tab.Children.Add(shearGrid);tab.Children.Add(punchingGrid);
        Note(tab,"Reviewed signed ULS comparison only. A result within a whole-width sectional limit is not a local or whole-raft PASS. Punching remains NOT CHECKED.");
        Button(tab,"Load reviewed signed ULS cut demand comparison",()=>
        {
            shearResults.ItemsSource=null;
            if(multiPlan is null||shearLayout is null)throw new InvalidOperationException("Plan reviewed reinforcement geometry first.");
            var file=new OpenFileDialog{Filter="Reviewed cut demand (*.json)|*.json",CheckFileExists=true};
            if(file.ShowDialog(this)!=true)return;
            if(new FileInfo(file.FileName).Length>1000000)throw new ArgumentException("Excessive demand input.");
            using var doc=JsonDocument.Parse(File.ReadAllBytes(file.FileName));Unique(doc.RootElement);
            var q=doc.RootElement.Deserialize<ReviewedShear>(MultiJson)??throw new ArgumentException("Missing reviewed cut demand.");
            var cut=MultiRaftShear.Create(multiPlan,shearLayout).Cuts.Single(x=>x.Id==q.CutId);
            var result=MultiRaftShear.Compare(multiPlan,shearLayout,cut,q.Demand,q.Reference);
            shearResults.ItemsSource=new[]{result};
        });
        tab.Children.Add(shearResults);
        Note(tab,"Primary SAFE route: dimensioned Joint Force with X/Y punching size, optional separate virtual Stiff footprint. Physical drop/pedestal regions use tab 7, not overlapping Stiff and physical concrete. No inferred rotation/edge/wall punching. All new reference-offset cases require native verification.");
        var loadRow=Row(tab);Labeled(loadRow,"Footprint geometry basis",footprintBasis,210);
        Labeled(loadRow,"Column load distribution",loadType,225);
        Labeled(loadRow,"Stiff area",stiffType,275);
        Labeled(loadRow,"Reviewed transfer / geometry evidence",transferEvidence,400);
        foreach(var box in new[]{footprintBasis,loadType,stiffType})box.SelectionChanged+=(s,e)=>InvalidateLoadPreview();
        transferEvidence.TextChanged+=(s,e)=>InvalidateLoadPreview();
        var pidRow=Row(tab);Labeled(pidRow,"Explicit ETABS24 PID for current exact saved source",columnPid,400);
        columnPid.TextChanged+=(s,e)=>{columnRead=null;InvalidateLoadPreview();};
        Button(tab,"Read current exact ETABS source column geometry (read-only)",()=>
        {
            InvalidateLoadPreview();columnRead=null;
            var p=multiPlan??throw new InvalidOperationException("Load and review current source model definition.");
            if(!int.TryParse(columnPid.Text,NumberStyles.None,CultureInfo.InvariantCulture,out var pid)||pid<1)
                throw new ArgumentException("Enter exact running ETABS PID.");
            var session=FoundationDesigner.ETABS24.Etabs24CombinationSession.AttachExisting(pid,p.Request.Source.Catalog.Model.ModelPath);
            columnRead=session.ReadColumnFootprints(p.Request.Source.Catalog,p.Request.Source.Joints.Select(j=>j.JointId).ToArray());
            columnGrid.ItemsSource=columnRead.Columns;
            loadStatus.Text="Column observations read; review status and select preview. No source changes.";
        });
        Button(tab,"Load read-only column observations JSON",()=>
        {
            InvalidateLoadPreview();columnRead=null;
            var file=new OpenFileDialog{Filter="Column observations (*.json)|*.json",CheckFileExists=true};
            if(file.ShowDialog(this)!=true)return;
            if(new FileInfo(file.FileName).Length>1000000)throw new ArgumentException("Oversize observations.");
            using var doc=JsonDocument.Parse(File.ReadAllBytes(file.FileName));Unique(doc.RootElement);
            columnRead=doc.RootElement.Deserialize<ColumnLoadPreview.ColumnSource>(MultiJson)??throw new ArgumentException("Missing observations.");
        });
        Note(tab,"Reference target X/Y may be edited from the immutable ETABS source coordinates. A reviewed evidence note is mandatory for any shift; signed moments are transferred to the new target, not silently copied. Recalculate strip/grade plan after every edit.");referenceGrid.CellEditEnding+=(s,e)=>InvalidateMulti();tab.Children.Add(referenceGrid);
        Button(tab,"Preview selected load transfer and footprint",BuildLoadPreview);
        tab.Children.Add(loadStatus);tab.Children.Add(columnGrid);tab.Children.Add(loadGrid);
        Note(tab,"Fixed-center preliminary raft sizing. Existing selected SLS combinations and gross allowable bearing are used; no uplift follows the reviewed request. Enter explicit settlement limit; actual settlement and contact need nonlinear SAFE results.");
        var sizes=Row(tab);Labeled(sizes,"Min length m",minLength,130);Labeled(sizes,"Max length m",maxLength,130);
        Labeled(sizes,"Min width m",minWidth,130);Labeled(sizes,"Max width m",maxWidth,130);Labeled(sizes,"Increment m",sizeStep,130);
        Labeled(sizes,"Settlement limit mm",settlementLimit,170);
        foreach(var t in new[]{minLength,maxLength,minWidth,maxWidth,sizeStep,settlementLimit})t.TextChanged+=(s,e)=>InvalidateSizing();
        Button(tab,"Find smallest preliminary screened raft geometry",()=>
        {
            InvalidateSizing();var current=loadPreview??throw new InvalidOperationException("Review column footprint/load mode first.");
            double R(TextBox t)=>double.TryParse(t.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var v)&&double.IsFinite(v)?v:throw new ArgumentException("Enter finite sizing inputs.");
            sizingPreview=MultiRaftSizingPreview.Find(current.Request,new(R(minLength),R(maxLength),R(minWidth),R(maxWidth),R(sizeStep),R(settlementLimit)));
            sizingGrid.ItemsSource=sizingPreview.Trials;
            sizingStatus.Text=sizingPreview.Selected is { } selected?$"Trial {selected.LengthM} × {selected.WidthM} m, governing {selected.GoverningBearingCase}; preliminary only. Settlement NOT CHECKED.":sizingPreview.OverallStatus;
        });
        tab.Children.Add(sizingStatus);tab.Children.Add(sizingGrid);
        Button(tab,"Export selected finite-patch geometry for existing SAFE model-definition generator",()=>
        {
            if(loadPreview is null||!loadPreview.ExistingFinitePatchGeneratorEligible)
                throw new InvalidOperationException("Point/stiff preview cannot be exported as a native finite-patch generation request.");
            var request=sizingPreview?.SelectedRequest??loadPreview.Request;
            if(sizingPreview is not null&&sizingPreview.SelectedRequest is null)
                throw new InvalidOperationException("No selected preliminary trial; no geometry export.");
            var verified=MultiRaftHandoff.Create(request);
            var file=new SaveFileDialog{DefaultExt=".json",FileName="reviewed-finite-patch-definition",Filter="Manifest (*.json)|*.json"};
            if(file.ShowDialog(this)!=true)return;
            using var output=new FileStream(file.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(output,verified.Request,MultiJson);
        });
        Button(tab,"Export guarded alternative SAFE model-definition manifest",()=>
        {
            if(loadPreview is null)throw new InvalidOperationException("Review current load method and footprint first.");
            if(sizingPreview is not null&&sizingPreview.SelectedRequest is null)throw new InvalidOperationException("No preliminary trial selected.");
            var request=sizingPreview?.SelectedRequest??loadPreview.Request;
            var manifest=new SafeAlternativeDefinition.Manifest(request,columnRead,loadPreview.Options);
            _=SafeAlternativeDefinition.Prepare(manifest);
            var dialog=new SaveFileDialog{DefaultExt=".json",FileName="alternative-model-definition-NOT-FOR-CONSTRUCTION",Filter="Manifest (*.json)|*.json"};
            if(dialog.ShowDialog(this)!=true)return;
            using var output=new FileStream(dialog.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(output,manifest,MultiJson);
        });
        Button(tab,"Export traceable alternative load preview report",()=>
        {
            if(loadPreview is null)throw new InvalidOperationException("Recalculate current load preview.");
            var dialog=new SaveFileDialog{DefaultExt=".json",FileName="reviewed-column-load-PREVIEW-NOT-FOR-CONSTRUCTION",Filter="Preview report (*.json)|*.json"};
            if(dialog.ShowDialog(this)!=true)return;
            using var output=new FileStream(dialog.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(output,new{status=loadPreview.Status,structuralDesign="NOT_CHECKED",analysis="NOT_RUN",
                preview=loadPreview,sizing=sizingPreview,source=columnRead,baselineDesignStrips=MultiRaftHandoff.Create(loadPreview.Request).DesignStrips,
                selectedTrialDesignStrips=sizingPreview?.SelectedRequest is { } selectedRequest?MultiRaftHandoff.Create(selectedRequest).DesignStrips:null,nativeModelIdentity="NONE",nativeResultIdentity="NONE",
                limitations="Native point loads, punching dimensions and Stiff area not qualified; no automatic design approval."},MultiJson);
        });
        InvalidateMulti();
    }

    private void InvalidateMulti(){InvalidateLoadPreview();multiPlan=null;shearLayout=null;shearResults.ItemsSource=null;shearGrid.ItemsSource=null;punchingGrid.ItemsSource=null;stripGrid.ItemsSource=null;multiCases.ItemsSource=null;gradeSummary.Text="No current preview. Strength and crack-width NOT CHECKED.";}
    private void InvalidateSizing(){sizingPreview=null;sizingGrid.ItemsSource=null;sizingStatus.Text="No current sizing search.";}
    private void InvalidateLoadPreview(){InvalidateSizing();loadPreview=null;columnGrid.ItemsSource=null;loadGrid.ItemsSource=null;loadStatus.Text="No current alternative load preview.";}
    private void BuildLoadPreview()
    {
        InvalidateLoadPreview();
        var p=multiPlan??throw new InvalidOperationException("Recalculate model-definition preview first.");
        string evidence=transferEvidence.Text.Trim();
        var basis=footprintBasis.SelectedItem as string??throw new ArgumentException("Select footprint basis.");
        if(loadType.SelectedItem is not ColumnLoadPreview.LoadMethod method||stiffType.SelectedItem is not ColumnLoadPreview.StiffZone zone)
            throw new ArgumentException("Select load distribution and stiffness-zone option.");
        var selections=p.Request.Footprints.Select(f=>new ColumnLoadPreview.Selection(f.JointId,basis,f.LengthX,f.WidthY,evidence)).ToArray();
        loadPreview=ColumnLoadPreview.Create(p.Request,columnRead,new(method,zone,selections,evidence));
        columnGrid.ItemsSource=loadPreview.Footprints;
        loadGrid.ItemsSource=loadPreview.Cases.Select(c=>new{c.SourceCase,c.LimitState,c.SafeCase,c.Factor,c.DownKn,c.MxKnM,c.MyKnM,PointCount=c.PointLoads.Count}).ToArray();
        loadStatus.Text=$"{loadPreview.Status}; {loadPreview.StiffZonePanels.Count} footprint panels proposed for stiff-zone review only. Current native generation manifest remains separate. No native analysis or structural design.";
    }
    private void LoadMultiRequest(string path)
    {
        InvalidateMulti();multiOriginal=null;columnRead=null;referenceRows=[];referenceGrid.ItemsSource=null;
        var info=new FileInfo(path);if(info.Length<2||info.Length>8_000_000)throw new ArgumentException("Reviewed request must be at most 8 MB.");
        using var document=JsonDocument.Parse(File.ReadAllBytes(path));
        Unique(document.RootElement);
        var loaded=document.RootElement.Deserialize<MultiRaftHandoff.Request>(MultiJson)??throw new ArgumentException("Missing request.");
        // Verify imported plan before putting any values into the UI.
        _=MultiRaftHandoff.Create(loaded);
        multiOriginal=loaded;referenceRows=loaded.Source.Joints.Select(j=>new RaftReferenceRow(j,loaded.Footprints.Single(f=>f.JointId==j.JointId))).ToArray();referenceGrid.ItemsSource=referenceRows;
        loadingGrades=true;
        try
        {
            concreteGrade.SelectedItem=loaded.Grades.ConcreteGrade;reinforcementGrade.SelectedItem=loaded.Grades.ReinforcementGrade;
            concreteE.Text=loaded.Material.ElasticModulusKpa.ToString("G17",CultureInfo.InvariantCulture);
            steelFu.Text=loaded.Grades.FuMpa.ToString("G17",CultureInfo.InvariantCulture);
            steelE.Text=loaded.Grades.ElasticSteelMpa.ToString("G17",CultureInfo.InvariantCulture);
            steelAlpha.Text=loaded.Grades.ThermalSteelPerC.ToString("G17",CultureInfo.InvariantCulture);
            gradeEvidence.Text=loaded.Grades.ReviewedMaterialEvidence;
        }
        finally{loadingGrades=false;}
        InvalidateMulti();
    }
    private static void Unique(JsonElement e)
    {
        if(e.ValueKind==JsonValueKind.Object){var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(var field in e.EnumerateObject())
        {if(!keys.Add(field.Name))throw new ArgumentException("Duplicate request field: "+field.Name);Unique(field.Value);}}
        else if(e.ValueKind==JsonValueKind.Array)foreach(var item in e.EnumerateArray())Unique(item);
    }
    private void BuildMultiPreview()
    {
        InvalidateMulti();
        var original=multiOriginal??throw new InvalidOperationException("Load a reviewed multi-support request first.");
        string c=concreteGrade.SelectedItem as string??throw new ArgumentException("Select concrete grade.");
        string s=reinforcementGrade.SelectedItem as string??throw new ArgumentException("Select reinforcement grade.");
        double ReadNumber(TextBox input,string label)=>double.TryParse(input.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var v)&&double.IsFinite(v)
            ? v:throw new ArgumentException("Enter finite "+label);
        var grades=new RaftDesignInputs.Grades(c,s,RaftDesignInputs.Fy(s),ReadNumber(steelFu,"fu MPa"),ReadNumber(steelE,"steel Es MPa"),
            ReadNumber(steelAlpha,"steel thermal coefficient"),gradeEvidence.Text.Trim());
        if(!referenceGrid.CommitEdit(DataGridEditingUnit.Cell,true)||!referenceGrid.CommitEdit(DataGridEditingUnit.Row,true))throw new ArgumentException("Finish valid reference coordinates.");
        if(referenceRows.Length!=original.Footprints.Count)throw new ArgumentException("Reference roster mismatch.");
        var revised=original.Footprints.Select(f=>{var r=referenceRows.Single(x=>x.Joint==f.JointId);bool shifted=r.ReferenceX!=r.SourceX||r.ReferenceY!=r.SourceY;return f with{ReferenceX=shifted?r.ReferenceX:null,ReferenceY=shifted?r.ReferenceY:null,ReviewedReferenceEvidence=shifted?r.Evidence:null};}).ToArray();
        var req=original with{Footprints=revised,Grades=grades,Material=original.Material with{Name=c,CompressiveStrengthMpa=RaftDesignInputs.Fck(c),ElasticModulusKpa=ReadNumber(concreteE,"concrete E kPa")}};
        multiPlan=MultiRaftHandoff.Create(req);
        stripGrid.ItemsSource=multiPlan.DesignStrips;
        multiCases.ItemsSource=multiPlan.Cases.Select(x=>new{x.SourceName,x.LimitState,x.VerticalDownKn,x.MxKnM,x.MyKnM,x.RigidQMinKpa,x.RigidQMaxKpa,x.SlsScreen}).ToArray();
        gradeSummary.Text=$"{c}: fck={req.Material.CompressiveStrengthMpa} MPa; {s}: fy={grades.FyMpa} MPa, reviewed fu={grades.FuMpa} MPa. A={multiPlan.DesignStrips.Count(x=>x.Layer=="A")}, B={multiPlan.DesignStrips.Count(x=>x.Layer=="B")}, {multiPlan.Panels.Count} panels. Strength and crack-width NOT CHECKED.";
    }
    internal void SmokeMultiRaft(string json,string directory)
    {
        LoadMultiRequest(json);BuildMultiPreview();
        if(multiPlan is null||multiPlan.DesignStrips.Count!=14||multiPlan.StructuralDesignStatus!="NOT_CHECKED"||
            !gradeSummary.Text.Contains("M30")||!gradeSummary.Text.Contains("Fe500"))
            throw new InvalidOperationException("Expected exact A/B strips and grade labels.");
        footprintBasis.SelectedItem="ManualReviewed";loadType.SelectedItem=ColumnLoadPreview.LoadMethod.PointForceAndMoment;
        stiffType.SelectedItem=ColumnLoadPreview.StiffZone.NativeStiffAreaPendingQualification;transferEvidence.Text="Synthetic GUI smoke only";
        BuildLoadPreview();
        if(loadPreview is null||loadPreview.ExistingFinitePatchGeneratorEligible||loadPreview.Cases.Any(c=>c.PointLoads.Count!=2))
            throw new InvalidOperationException("Preview-only point/stiff state invalid.");
        loadType.SelectedItem=ColumnLoadPreview.LoadMethod.SignedFinitePatch;
        if(loadPreview is not null)throw new InvalidOperationException("Load mode change retained stale preview.");
        stiffType.SelectedItem=ColumnLoadPreview.StiffZone.None;
        BuildLoadPreview();
        if(loadPreview is null||!loadPreview.ExistingFinitePatchGeneratorEligible||loadPreview.Cases.Any(c=>c.PointLoads.Count!=0))
            throw new InvalidOperationException("Expected finite patch only.");
        sizingPreview=MultiRaftSizingPreview.Find(loadPreview.Request,new(6,8,5,6,1,25));
        if(sizingPreview.Selected is null||sizingPreview.SettlementStatus!="NOT_CHECKED_REQUIRES_NONLINEAR_SAFE_RESULTS")
            throw new InvalidOperationException("Preliminary sizing smoke failed.");
        transferEvidence.Text="Changed evidence";
        if(loadPreview is not null||sizingPreview is not null)throw new InvalidOperationException("Stale sizing or transfer preview.");
        tabs.SelectedIndex=5;
        surface.Measure(new Size(1160,790));surface.Arrange(new Rect(0,0,1160,790));surface.UpdateLayout();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1160,790,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(surface);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(directory);using(var f=File.Create(Path.Combine(directory,"multi-strip-grades.png")))png.Save(f);
        concreteGrade.SelectedItem="M35";if(multiPlan is not null||!string.IsNullOrEmpty(concreteE.Text)||!string.IsNullOrEmpty(gradeEvidence.Text))
            throw new InvalidOperationException("Grade change leaves stale plan or evidence.");
        File.WriteAllText(Path.Combine(directory,"multi-strip-grade-smoke.txt"),"PASS offline grade selection, explicit 1m A/B strip plan, point/stiff preview-only and finite-patch exclusivity, preliminary sizing NOT CHECKED settlement, change invalidates previews, no structural PASS. No CSI session.");
    }
}
