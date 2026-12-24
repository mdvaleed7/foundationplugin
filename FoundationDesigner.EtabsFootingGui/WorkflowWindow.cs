using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using FoundationDesigner.Core.Models;
using FoundationDesigner.ETABS;
using FoundationDesigner.ETABS24;
using Microsoft.Win32;
using F=FoundationDesigner.Core.Analysis.ConstrainedFootingSize;

namespace FoundationDesigner.EtabsFootingGui;

internal interface IConnection
{
    EtabsCombinationCatalog ReadCatalog();
    BoundFootingSource Read(EtabsCombinationCatalog catalog,IReadOnlyList<EtabsCombinationAssignment> choices,string joint);
}
internal sealed class LiveConnection(Etabs24CombinationSession s):IConnection
{
    public EtabsCombinationCatalog ReadCatalog()=>s.ReadCatalog();
    public BoundFootingSource Read(EtabsCombinationCatalog c,IReadOnlyList<EtabsCombinationAssignment> a,string j)=>s.ImportFootingSource(c,a,j);
}
public sealed class ComboRow(EtabsDefinedCombination c):INotifyPropertyChanged
{
    private string assignment="Skip";
    public string Name=>c.Name;
    public string Readiness=>c.Availability.ToString();
    public string Terms=>string.Join(" + ",c.Terms.Select(x=>$"{x.Factor:G5} × {x.Name} ({x.ItemKind})"));
    public string Assignment
    {
        get=>assignment; set {if(assignment==value) return;assignment=value;PropertyChanged?.Invoke(this,new(nameof(Assignment)));}
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
internal sealed partial class WorkflowWindow:Window
{
    private readonly Func<int,string,IConnection> connect;
    private readonly Dictionary<string,TextBox> fields=[];
    private readonly TabControl tabs=new();
    private readonly DataGrid comboGrid=new(){Height=275,AutoGenerateColumns=false,CanUserAddRows=false};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold};
    private readonly TextBlock summary=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,10)};
    private readonly DataGrid resultGrid=new(){Height=200,AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false};
    private readonly DataGrid actionGrid=new(){Height=145,AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false};
    private readonly Canvas plan=new(){Width=425,Height=290, Background=new SolidColorBrush(Color.FromRgb(232,241,250))};
    private readonly CheckBox noUplift=new(){Content="Require strictly positive SLS pressure (no uplift)",IsChecked=true};
    private readonly CheckBox netAttested=new(){Content="Geotechnical net allowable specifically means gross pressure minus the stated uniform reference"};
    private readonly CheckBox gauges=new(){Content="Permit documented in-plane numerical gauges in SAFE (not sliding capacity)"};
    private readonly ComboBox basis=new(){ItemsSource=new[]{"Gross","Net: gross minus explicit uniform reference"},SelectedIndex=0};
    private readonly ComboBox selfWeight=new(){ItemsSource=new[]{"Select explicit treatment","IncludedInSuppliedActions","ExcludedExplicitly"},SelectedIndex=0};
    private List<ComboRow> combos=[];
    private IConnection? bound;
    private EtabsCombinationCatalog? catalog;
    private BoundFootingSource? imported;
    private F.SearchResult? sized;
    private OwnedSafe22? ownedSafe;
    private readonly TextBox safeGenerator=new(){Padding=new Thickness(5)};
    private readonly CheckBox safeAnalyze=new(){Content="Run and verify nonlinear cases",IsChecked=false};
    private readonly TextBlock safeSummary=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
    private F.Geometry? selectedGeometry;
    private F.Criteria? selectedCriteria;
    private readonly DockPanel surface=new(){Margin=new Thickness(14),Background=new SolidColorBrush(Color.FromRgb(241,245,249))};

    internal WorkflowWindow(Func<int,string,IConnection> factory)
    {
        connect=factory;
        Title="Foundation Designer | ETABS to SAFE";
        Width=1200;Height=820;MinWidth=880;MinHeight=675;Content=surface;
        var heading=new TextBlock{Text="ETABS combinations → footing sizing → SAFE handoff",FontSize=25,FontWeight=FontWeights.Bold,
            Foreground=new SolidColorBrush(Color.FromRgb(23,49,76)),Margin=new Thickness(0,6,0,12)};
        DockPanel.SetDock(heading,Dock.Top); surface.Children.Add(heading);
        var footer=new StackPanel();
        footer.Children.Add(status);
        footer.Children.Add(new TextBlock{Text="Read-only ETABS. Structural design, punching and reinforcement: NOT CHECKED.",TextWrapping=TextWrapping.Wrap});
        DockPanel.SetDock(footer,Dock.Bottom); surface.Children.Add(footer);
        surface.Children.Add(tabs);
        var source=Tab("1  Source and assignments");
        Note(source,"Open and analyze your ETABS 24 model yourself. This app reads the exact saved, locked model and existing result selection; it will not change either.");
        var sourceRow=Row(source);
        Field(sourceRow,"pid","ETABS process ID",135,ClearSource);
        Field(sourceRow,"path","Exact open EDB path",570,ClearSource);
        Button(sourceRow,"Browse for exact EDB",()=>
        {
            var d=new OpenFileDialog{Filter="ETABS model (*.edb)|*.edb",CheckFileExists=true};
            if(d.ShowDialog(this)==true) fields["path"].Text=d.FileName;
        });
        Button(source,"Read actual combinations",LoadCatalog);
        comboGrid.Columns.Add(new DataGridTextColumn{Header="Actual ETABS combination",Binding=new Binding("Name"),IsReadOnly=true,Width=220});
        comboGrid.Columns.Add(new DataGridTextColumn{Header="Technical readiness",Binding=new Binding("Readiness"),IsReadOnly=true,Width=170});
        comboGrid.Columns.Add(new DataGridComboBoxColumn{Header="Assign manually",Width=135,ItemsSource=new[]{"Skip","SLS","ULS"},
            SelectedItemBinding=new Binding("Assignment"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged}});
        comboGrid.Columns.Add(new DataGridTextColumn{Header="Component cases and factors",Binding=new Binding("Terms"),IsReadOnly=true,Width=390});
        source.Children.Add(comboGrid);
        Note(source,"Double-click Assign manually in each chosen row. Names do not mean SLS or ULS. Envelopes, nested/nonlinear and unselected results are not imported.");
        var joint=Row(source);
        Field(joint,"joint","Exact ETABS joint ID",200,ClearImport);
        Button(joint,"Import assigned joint actions",Import);
        var sg=Tab("2  SLS size inputs");
        Note(sg,"Enter explicit dimension bounds and increments. Positive P is downward; moments use global right-hand axes. Footing X/Y is parallel to global X/Y.");
        var dim=Row(sg);
        foreach(var (key,label) in new[]{("xmin","X minimum (m)"),("xmax","X maximum (m)"),("xstep","X increment (m)"),
            ("ymin","Y minimum (m)"),("ymax","Y maximum (m)"),("ystep","Y increment (m)"),("thick","Thickness (m)")})
            Field(dim,key,label,125,ClearSize);
        var col=Row(sg);
        foreach(var (key,label) in new[]{("cx","Column X (m)"),("cy","Column Y (m)"),("dx","Joint offset X (m)"),("dy","Joint offset Y (m)"),("height","Joint above base (m)")})
            Field(col,key,label,158,ClearSize);
        var q=Row(sg);
        Labeled(q,"Allowable bearing basis",basis,270);
        foreach(var (key,label) in new[]{("allow","Allowable (kPa)"),("gross","Extra SLS gross (kPa)"),("net","Net reference (kPa)")}) Field(q,key,label,155,ClearSize);
        netAttested.Margin=new Thickness(0,5,0,5);sg.Children.Add(netAttested);
        var k=Row(sg);
        foreach(var (key,label) in new[]{("spring","Spring (kN/m³)"),("settle","Optional settle limit (mm)"),("margin","No-uplift margin (kPa)")}) Field(k,key,label,175,ClearSize);
        noUplift.Margin=new Thickness(0,5,0,5);sg.Children.Add(noUplift);
        basis.SelectionChanged+=(s,e)=>ClearSize();netAttested.Click+=(s,e)=>ClearSize();noUplift.Click+=(s,e)=>ClearSize();
        Note(sg,"Compression-only model: partial uniaxial separation may be screened if no-uplift is not required. Biaxial separation is unresolved at this sizing stage. The SAFE handoff always specifies no tension.");
        Button(sg,"Calculate bounded SLS size",Size);
        var output=Tab("3  Results and SAFE handoff");
        output.Children.Add(summary); output.Children.Add(plan);output.Children.Add(resultGrid);
        Note(output,"Signed imported actions at the footing base reference (ULS shown as demand only).");
        foreach(var (header,property,width) in new[]{("ETABS combination","Name",212),("SLS / ULS","Stage",90),
            ("Fx (kN)","Fx",95),("Fy (kN)","Fy",95),("P down (kN)","P",110),("Mx base (kN·m)","Mx",120),
            ("My base (kN·m)","My",120),("Mz base (kN·m)","Mz",120)})
            actionGrid.Columns.Add(new DataGridTextColumn{Header=header,Binding=new Binding(property),Width=width});
        output.Children.Add(actionGrid);
        Note(output,"ULS reactions are retained as signed demand only. No capacity, detailing or reinforcement is computed. The export is an instruction manifest for a separate new SAFE model, not a live model mutation.");
        var mat=Row(output);
        foreach(var (key,label) in new[]{("material","Concrete material"),("emod","E (kPa)"),("nu","Poisson ratio"),
            ("thermal","Thermal / °C"),("fck","Strength (MPa)"),("uls","Extra ULS (kPa)")}) Field(mat,key,label,145,StaleSafeEvidence);
        var policy=Row(output); Labeled(policy,"SAFE self-weight treatment",selfWeight,260); policy.Children.Add(gauges);
        selfWeight.SelectionChanged+=(s,e)=>StaleSafeEvidence(); gauges.Click+=(s,e)=>StaleSafeEvidence();
        Button(output,"Export explicit SAFE handoff JSON",Export);
        Button(output,"Continue to dedicated SAFE generation",()=>tabs.SelectedIndex=3);
        var safeTab=Tab("4  Generate new SAFE model");
        Note(safeTab,"Optional SAFE22 generation: select the separately verified generator, start a new dedicated blank SAFE instance, then confirm. No existing SAFE instance can be selected. Current design status remains NOT CHECKED.");
        var runSafe=Row(safeTab);
        Labeled(runSafe,"Verified SAFE22 generator executable",safeGenerator,410);
        Button(runSafe,"Browse for verified generator",()=>
        {
            var file=new OpenFileDialog{Filter="SAFE generator (*.exe)|*.exe",CheckFileExists=true};
            if(file.ShowDialog(this)==true) safeGenerator.Text=file.FileName;
        });
        var runControls=Row(safeTab);
        Button(runControls,"Start new dedicated SAFE 22",LaunchSafe);
        Button(runControls,"Forget reserved PID (do not close SAFE)",()=>
        {
            ownedSafe=null;
            safeSummary.Text="Reservation cleared. The existing SAFE window was not closed or modified.";
        });
        runControls.Children.Add(safeAnalyze);
        var runButton=new Button{Content="Confirm and generate new SAFE model",Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,5,10,5)};
        runButton.Click+=GenerateSafe;safeTab.Children.Add(runButton);safeTab.Children.Add(safeSummary);
        string packagedGenerator=Path.Combine(AppContext.BaseDirectory,"safe-generator","FoundationDesigner.SAFE22.exe");
        if(File.Exists(packagedGenerator)) safeGenerator.Text=packagedGenerator; // verified by hardcoded digest before use
        AddDesignReviewTab();
        AddMultiRaftTab();
        AddPhysicalRaftTab();
        AddNativeProvidedRebarTab();
        AddVariableRaftRebarTab();
        status.Text="Select the exact already-open ETABS model and PID.";
    }
    private StackPanel Tab(string title)
    {
        var body=new StackPanel{Margin=new Thickness(14)};
        tabs.Items.Add(new TabItem{Header=title,Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        return body;
    }
    private static WrapPanel Row(Panel p)
    {
        var q=new WrapPanel{Margin=new Thickness(0,5,0,5)};p.Children.Add(q);return q;
    }
    private static void Note(Panel p,string message)=>p.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)});
    private static void Labeled(Panel p,string label,FrameworkElement control,double width)
    {
        var block=new StackPanel{Width=width,Margin=new Thickness(0,0,10,4)};
        block.Children.Add(new Label{Content=label,Target=control}); block.Children.Add(control); p.Children.Add(block);
    }
    private void Field(Panel p,string key,string label,double width,Action? changed=null)
    {
        var f=new TextBox{Padding=new Thickness(5)};
        fields.Add(key,f);Labeled(p,label,f,width);
        if(changed is not null) f.TextChanged+=(s,e)=>changed();
    }
    private void Button(Panel p,string label,Action action)
    {
        var b=new Button{Content=label,Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,5,10,5)};
        b.Click+=(s,e)=>{try{action();}catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or NotSupportedException or TypeLoadException or System.Text.Json.JsonException){status.Text=$"NOT CHECKED: {ex.Message}";}};
        p.Children.Add(b);
    }
    private void ClearSource()
    {
        bound=null;catalog=null;combos=[];comboGrid.ItemsSource=null;ClearImport();
    }
    private void ClearImport(){imported=null;ClearSize();}
    private void ClearSize()
    {
        InvalidateDesignReview(); sized=null;selectedGeometry=null;selectedCriteria=null; summary.Text="No current sizing result.";
        resultGrid.ItemsSource=null; actionGrid.ItemsSource=null; plan.Children.Clear();
        if(!string.IsNullOrWhiteSpace(safeSummary.Text)) safeSummary.Text="Foundation inputs changed; prior SAFE evidence is not current. Use a new dedicated model for regeneration.";
        status.Text="Inputs changed. Recalculate before export.";
    }
    private void LoadCatalog()
    {
        ClearSource();
        if(!int.TryParse(fields["pid"].Text, NumberStyles.None,CultureInfo.InvariantCulture,out int pid)||pid<1)
            throw new ArgumentException("Enter the explicit running ETABS process ID.");
        bound=connect(pid,fields["path"].Text.Trim());
        catalog=bound.ReadCatalog();
        combos=catalog.Combinations.Select(c=>new ComboRow(c)).ToList();
        foreach(var row in combos) row.PropertyChanged+=(s,e)=>ClearImport();
        comboGrid.ItemsSource=combos;
        status.Text=$"Read {combos.Count} actual combination(s); ETABS {catalog.Model.ProductVersion}, {catalog.Model.Units}, {(catalog.Model.Locked?"locked":"unlocked: results not ready")}. Set assignments manually.";
    }
    private void Import()
    {
        comboGrid.CommitEdit(DataGridEditingUnit.Cell,true);
        comboGrid.CommitEdit(DataGridEditingUnit.Row,true);
        ClearImport();
        if(bound is null||catalog is null) throw new InvalidOperationException("Read the bound model catalog first.");
        var rows=combos.Where(r=>r.Assignment!="Skip").Select(r=>new EtabsCombinationAssignment(r.Name,
            EtabsExplicitAssignments.ParseLimitState(r.Assignment))).ToArray();
        _=EtabsExplicitAssignments.Build(catalog,rows);
        imported=bound.Read(catalog,rows,fields["joint"].Text.Trim());
        status.Text=$"Read {imported.Import.Reactions.Count} explicit concurrent reaction(s) at joint {imported.Joint.JointId}. Source selection unchanged.";
        tabs.SelectedIndex=1;
    }
    private double Read(string id)
    {
        if(!double.TryParse(fields[id].Text,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)||!double.IsFinite(n))
            throw new ArgumentException($"Require a finite numeric value for '{id}' (decimal point).");
        return n;
    }
    private double? Optional(string id)=>string.IsNullOrWhiteSpace(fields[id].Text)?null:Read(id);
    private void Size()
    {
        ClearSize();
        if(imported is null) throw new InvalidOperationException("Import the current named combinations first.");
        var g=new F.Geometry(new(Read("xmin"),Read("xmax"),Read("xstep")),new(Read("ymin"),Read("ymax"),Read("ystep")),
            Read("thick"),Read("cx"),Read("cy"),Read("dx"),Read("dy"),Read("height"));
        var c=new F.Criteria(basis.SelectedIndex==0?F.BearingBasis.Gross:F.BearingBasis.NetGrossMinusExplicitUniformReference,
            Read("allow"),Read("gross"),Optional("net"),netAttested.IsChecked==true,noUplift.IsChecked==true,Read("margin"),
            Optional("spring"),Optional("settle")/1000);
        sized=F.Select(g,c,SafeFoundationHandoff.Actions(imported));
        selectedGeometry=g;selectedCriteria=c;
        actionGrid.ItemsSource=sized.SignedActions.Select(a=>new
        {
            a.Source.Name,Stage=a.Source.Stage==LoadCombinationType.Service?"SLS":"ULS",
            a.Source.Fx,a.Source.Fy,P=a.Source.DownwardP,Mx=a.MxAtBase,My=a.MyAtBase,Mz=a.MzAtBase
        }).ToList();
        if(sized.Selection is {} best)
        {
            summary.Text=FormattableString.Invariant($"Selected candidate {best.LengthX:F3} × {best.WidthY:F3} m, thickness {g.ThicknessM:F3} m. Governing bearing: {best.GoverningBearingCombo}. Contact/bearing screen only. {sized.Evaluated} trials; {sized.UnknownContact} earlier unresolved contact trial(s).");
            resultGrid.ItemsSource=best.Checks;
            DrawPlan(g,best);
        }
        else summary.Text=$"{sized.Status}: {sized.Evaluated} trials, {sized.UnknownContact} unresolved contact, {sized.RejectedNoUplift} contact rejects, {sized.RejectedPressureOrSettlement} pressure/settlement rejects. No accepted size or SAFE export.";
        tabs.SelectedIndex=2;
        status.Text="ULS capacity and full structural design: NOT CHECKED.";
    }
    private void DrawPlan(F.Geometry g,F.Candidate c)
    {
        double scale=Math.Min(350/c.LengthX,220/c.WidthY),l=c.LengthX*scale,b=c.WidthY*scale;
        const double cx=212,cy=147;
        Rect(cx-l/2,cy-b/2,l,b,Brushes.LightSteelBlue,Brushes.SteelBlue);
        Rect(cx+g.JointOffsetX*scale-g.ColumnX*scale/2,cy-g.JointOffsetY*scale-g.ColumnY*scale/2,
            g.ColumnX*scale,g.ColumnY*scale,Brushes.MidnightBlue,Brushes.MidnightBlue);
        Label("+X →",350,250);Label("+Y ↑",28,20);
        void Rect(double x,double y,double w,double h,Brush fill,Brush stroke)
        {
            var r=new Rectangle{Width=w,Height=h,Fill=fill,Stroke=stroke,StrokeThickness=2};
            Canvas.SetLeft(r,x);Canvas.SetTop(r,y);plan.Children.Add(r);
        }
        void Label(string text,double x,double y){var t=new TextBlock{Text=text};Canvas.SetLeft(t,x);Canvas.SetTop(t,y);plan.Children.Add(t);}
    }
    private SafeFoundationHandoff.Manifest BuildManifest()
    {
        if(imported is null||sized?.Selection is null||selectedGeometry is null||selectedCriteria is null)
            throw new InvalidOperationException("A current verified selection is required before export.");
        if(selfWeight.SelectedIndex<1) throw new ArgumentException("Explicitly select the SAFE self-weight treatment.");
        return SafeFoundationHandoff.Create(imported,selectedGeometry,selectedCriteria,
            new(fields["material"].Text.Trim(),Read("emod"),Read("nu"),Read("thermal"),Read("fck")),
            new(gauges.IsChecked==true,selfWeight.SelectedItem!.ToString()!),Optional("uls"));
    }

    private void StaleSafeEvidence()
    {
        if(!string.IsNullOrWhiteSpace(safeSummary.Text))
            safeSummary.Text="SAFE modeling inputs changed; prior SAFE evidence is not current.";
    }
    private void LaunchSafe()
    {
        if(ownedSafe is not null)
            throw new InvalidOperationException("A dedicated SAFE launch is already pending. Use it once or cancel its reservation below.");
        ownedSafe=OwnedSafe22.OpenNew();
        safeSummary.Text=$"Dedicated SAFE 22 PID {ownedSafe.Pid} started. In that window confirm it remains blank and Untitled. Do not open any other file in it.";
    }
    private async void GenerateSafe(object sender,RoutedEventArgs e)
    {
        try
        {
            var who=ownedSafe??throw new InvalidOperationException("Launch a new dedicated SAFE 22 instance from this window first.");
            who.Verify();
            var manifest=BuildManifest();
            if(string.IsNullOrWhiteSpace(safeGenerator.Text))
                throw new InvalidOperationException("Choose the verified SAFE22 generator first.");
            string binary=safeGenerator.Text.Trim();
            bool analyze=safeAnalyze.IsChecked==true;
            int cases=manifest.IndependentCases.Count;
            var criteria=selectedCriteria!;
            var confirm=MessageBox.Show(this,
                $"Generate {manifest.Geometry.LengthXM:G6} × {manifest.Geometry.WidthYM:G6} m with {cases} independent factor-one cases in NEW SAFE 22 PID {who.Pid} only? Confirm this specific instance is blank and Untitled. SAFE executable: {who.Exe}. Start: {new DateTime(who.UtcStartTicks,DateTimeKind.Utc):u}. The generator rechecks identity and blank status, then writes a unique new FDB under {SafeGuiHandoff.QaRoot}. It will not write an existing SAFE/ETABS project. " +
                (analyze?"It will also run nonlinear analysis. ":"It will not run analysis. ") +
                "Structural design and reinforcement remain NOT CHECKED.",
                "Confirm new dedicated SAFE model",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No);
            if(confirm!=MessageBoxResult.Yes) return;
            ownedSafe=null; // one attempt only; it may already have saved on later failure
            safeSummary.Text="SAFE generator is running. Wait for the verified result. Do not change the dedicated SAFE window.";
            surface.IsEnabled=false;
            try
            {
                var result=await SafeGuiHandoff.RunAsync(binary,who,manifest,analyze);
                string heading=$"Saved isolated SAFE FDB: {result.ModelPath}\nSHA-256 {result.ModelSha256}\n{result.Panels} panels; {result.Nodes} model points. Structural design: NOT CHECKED.";
                if(result.Cases.Count==0)
                    safeSummary.Text=heading+"\nModel definition verified only. Nonlinear results and uplift were not checked.";
                else
                {
                    var lines=result.Cases.Select(c=>
                    {
                        string condition=c.SampledNoUplift switch {true=>"no uplift at checked samples",false=>"required SLS no-uplift criterion not met",_=>"sampled no-uplift not requested"};
                        if(c.LimitState=="SLS")
                        {
                            double basisPressure=c.PeakKpa-(criteria.Basis==F.BearingBasis.Gross?0:criteria.ExplicitNetReferenceKpa!.Value);
                            condition+=FormattableString.Invariant($"; sampled {criteria.Basis} peak {basisPressure:F3}/{criteria.AllowableKpa:F3} kPa ({(basisPressure>criteria.AllowableKpa?"exceeds supplied limit":"not above supplied limit")})");
                        }
                        if(c.ContactEstimate is { } ec) condition+=FormattableString.Invariant($"; mesh estimate contact {ec.ContactAreaM2:F4} / gap {ec.GapAreaM2:F4} m², {ec.SeparatedMeshNodes} separated node(s)");
                        if(c.GapWitnessCount>0) condition+=$"; {c.GapWitnessCount} matching gap sample(s)";
                        return FormattableString.Invariant($"{c.Combination} [{c.LimitState}/{c.SafeCase}]: Rz {c.UpwardKn:F3} kN, bearing-center Mx {c.ReactionMxKnM:F3} kN·m, My {c.ReactionMyKnM:F3} kN·m. Compression {c.MinKpa:F3}–{c.PeakKpa:F3} kPa ({c.PressureRows} pressure rows); peak sampled edge U3 {c.MaxEdgeUpM*1000:F3} mm; {condition}.");
                    });
                    safeSummary.Text=heading+"\n"+string.Join("\n",lines)+"\nSampled nonlinear evidence, not guaranteed extrema or a design pass.";
                }
            }
            finally { surface.IsEnabled=true; }
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or
            System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
        {
            safeSummary.Text="SAFE NOT VERIFIED: "+ex.Message;
        }
    }

    private void Export()
    {
        var model=BuildManifest();
        var dialog=new SaveFileDialog{Filter="SAFE handoff (*.json)|*.json",FileName="safe-foundation-handoff",DefaultExt=".json",OverwritePrompt=true};
        if(dialog.ShowDialog(this)==true) Save(dialog.FileName,model);
    }
    private static void Save(string path,SafeFoundationHandoff.Manifest model) =>
        File.WriteAllText(path,JsonSerializer.Serialize(model,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true}));

    internal void Smoke(string directory)
    {
        Directory.CreateDirectory(directory);
        Set(new(){["pid"]="42",["path"]="fictional-fixture.edb",["joint"]="1",["xmin"]="1.5",["xmax"]="2.5",["xstep"]="0.5",
            ["ymin"]="2",["ymax"]="2",["ystep"]="0.5",["thick"]="0.5",["cx"]="0.4",["cy"]="0.4",["dx"]="0",["dy"]="0",
            ["height"]="0.5",["allow"]="140",["gross"]="0",["spring"]="20000",["margin"]="0.01",["material"]="Synthetic M30",
            ["emod"]="25000000",["nu"]="0.2",["thermal"]="0",["fck"]="30",["uls"]="0"});
        selfWeight.SelectedIndex=2;
        LoadCatalog();
        if(combos.Count!=3) throw new InvalidOperationException("Missing actual UI catalog rows.");
        combos[0].Assignment="SLS"; combos[1].Assignment="ULS";
        Render("catalog.png");
        Import(); Size();
        if(sized?.Selection is not {LengthX:2,WidthY:2} || plan.Children.Count==0)
            throw new InvalidOperationException("Incorrect auto size or plan.");
        var model=BuildManifest();
        if(model.StructuralDesignStatus!="NOT_CHECKED"||model.IndependentCases.Count!=2||!model.Soil.CompressionOnly||
            model.IndependentCases[0].ForceGlobalKn.Fz!=-400||model.IndependentCases[0].MomentAtBaseCenterKnM.Mx!=30)
            throw new InvalidOperationException("SAFE handoff did not preserve precombined signs and states.");
        Save(Path.Combine(directory,"safe-handoff-synthetic.json"),model);
        SafeMockProof.Run(model,directory);
        tabs.SelectedIndex=3;
        Render("safe-generator.png");
        tabs.SelectedIndex=2;
        Render("sizing-preview.png");
        fields["allow"].Text="20";
        if(sized is not null||plan.Children.Count!=0) throw new InvalidOperationException("Stale preview not invalidated.");
        Size();
        if(sized?.Selection is not null) throw new InvalidOperationException("Infeasible case appeared accepted.");
        File.WriteAllText(Path.Combine(directory,"smoke.txt"),"PASS offscreen source catalog, explicit SLS/ULS assignment, bounded size, preview, signed SAFE JSON, stale-result invalidation and no-feasible sizing. Mock injected provider, not live ETABS.");
        void Set(Dictionary<string,string> d){foreach(var e in d) fields[e.Key].Text=e.Value;}
        void Render(string name)
        {
            surface.Measure(new Size(1160,790));surface.Arrange(new Rect(0,0,1160,790));surface.UpdateLayout();
            var img=new RenderTargetBitmap(1160,790,96,96,PixelFormats.Pbgra32);img.Render(surface);
            var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(img));
            using var f=File.Create(Path.Combine(directory,name));png.Save(f);
        }
    }
}
