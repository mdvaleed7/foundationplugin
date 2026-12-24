using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using FoundationDesigner.ETABS;
namespace FoundationDesigner.EtabsFootingGui;
public sealed class RegionSteelRow
{
    public string RegionId{get;set;}="";public string ConcreteGrade{get;set;}="";public string SteelGrade{get;set;}="";public double FyMpa{get;set;}public double TopCoverM{get;set;}public double BottomCoverM{get;set;}public double DiaXM{get;set;}public double DiaYM{get;set;}public double MinimumClearSpacingM{get;set;}public double MaximumCenterSpacingM{get;set;}public string Evidence{get;set;}="";
    public RegionSteelRow(){}
    internal VariableRaftRebarPlan.RegionSteel Read()=>new(RegionId,ConcreteGrade,SteelGrade,FyMpa,TopCoverM,BottomCoverM,DiaXM,DiaYM,MinimumClearSpacingM,MaximumCenterSpacingM,Evidence);
}
internal sealed partial class WorkflowWindow
{
    private PhysicalNativeDefinition.Manifest? variablePhysical;
    private VariableRaftRebarPlan.AutomaticResult? variableAutomatic;
    private readonly ObservableCollection<RegionSteelRow> variableRegionRows=[];
    private readonly TextBox variableResultHash=new();private readonly CheckBox variableSolidReview=new(){Content="Explicitly reviewed solid no openings (edge/corner design remains NOT CHECKED)"};
    private readonly TextBlock variableStatus=new(){TextWrapping=TextWrapping.Wrap};
    private readonly DataGrid variableRegionGrid=new(){Height=175,AutoGenerateColumns=true,CanUserAddRows=false,CanUserDeleteRows=false};
    private readonly DataGrid variablePlanGrid=new(){Height=225,AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false};
    private readonly DataGrid variableCoverageGrid=new(){Height=160,AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false};
    private void AddVariableRaftRebarTab(){
        var tab=Tab("9  Variable-depth raft reinforcement");Note(tab,"Automatic local bar band geometry: intersections of actual non-overlapping physical regions and exact orthogonal strips. Enter reviewed grade, cover and trial spacing per region. Generated bands and nominal count are only planning, not native placed reinforcement or certified design.");
        Button(tab,"Load reviewed physical generator manifest",()=>{variablePhysical=null;variableRegionRows.Clear();ClearVariable();var f=new OpenFileDialog{Filter="Physical manifest (*.json)|*.json",CheckFileExists=true};if(f.ShowDialog(this)!=true)return;using var j=ReadProvided(f.FileName);variablePhysical=j.RootElement.Deserialize<PhysicalNativeDefinition.Manifest>(MultiJson)??throw new ArgumentException("Missing physical model manifest.");_=PhysicalNativeDefinition.Prepare(variablePhysical);var grades=variablePhysical.Columns.Original.Grades;foreach(var r in variablePhysical.Geometry.Pedestals.Prepend(variablePhysical.Geometry.Base))variableRegionRows.Add(new(){RegionId=r.Id,ConcreteGrade=grades.ConcreteGrade,SteelGrade=grades.ReinforcementGrade,FyMpa=grades.FyMpa});});
        var row=Row(tab);Labeled(row,"Exact model SHA256 being reviewed",variableResultHash,600);tab.Children.Add(variableSolidReview);variableResultHash.TextChanged+=(s,e)=>ClearVariable();variableSolidReview.Checked+=(s,e)=>ClearVariable();variableSolidReview.Unchecked+=(s,e)=>ClearVariable();variableRegionGrid.CellEditEnding+=(s,e)=>ClearVariable();variableRegionGrid.ItemsSource=variableRegionRows;tab.Children.Add(variableRegionGrid);
        Button(tab,"Automatic region/strip reinforcement bands",()=>{_ = BuildVariable();});
        Button(tab,"Export automatic reviewed geometry and unresolved areas",()=>{var a=BuildVariable();var f=new SaveFileDialog{Filter="JSON draft (*.json)|*.json",FileName="variable-raft-rebar-plan-NOT-FOR-CONSTRUCTION.json"};if(f.ShowDialog(this)==true){using var outp=new FileStream(f.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);JsonSerializer.Serialize(outp,a,MultiJson);}});
        Button(tab,"Load separate local demand + actual provided band evidence",()=>{ClearVariable();var f=new OpenFileDialog{Filter="Reviewed local result JSON (*.json)|*.json",CheckFileExists=true};if(f.ShowDialog(this)!=true)return;using var j=ReadProvided(f.FileName);var q=j.RootElement.Deserialize<VariableRaftRebarPlan.Request>(MultiJson)??throw new ArgumentException("Missing band evidence.");ShowVariable(VariableRaftRebarPlan.Prepare(q));});
        tab.Children.Add(variableStatus);tab.Children.Add(variablePlanGrid);tab.Children.Add(variableCoverageGrid);Note(tab,"Exact local ULS/SLS result provenance and side-flow equilibrium/mesh convergence are required before conditional sectional comparison. Automatic trial count does not establish development, transitions, anchorage, one-way shear, punching, native required steel, crack-width or overall professional qualification.");
    }
    private void ClearVariable(){variableAutomatic=null;variablePlanGrid.ItemsSource=null;variableCoverageGrid.ItemsSource=null;variableStatus.Text="NOT CHECKED. Recalculate explicitly reviewed inputs.";}
    private VariableRaftRebarPlan.AutomaticResult BuildVariable(){if(!variableRegionGrid.CommitEdit(DataGridEditingUnit.Cell,true)||!variableRegionGrid.CommitEdit(DataGridEditingUnit.Row,true))throw new ArgumentException("Finish valid grid edits.");ClearVariable();var p=variablePhysical??throw new InvalidOperationException("Load physical model manifest first.");var a=VariableRaftRebarPlan.Automatic(new(p,variableResultHash.Text,variableSolidReview.IsChecked==true,variableRegionRows.Select(r=>r.Read()).ToArray()));variableAutomatic=a;if(a.Plan is not null)ShowVariable(a.Plan);variableStatus.Text+=$" Unresolved narrow bands: {a.UnresolvedBands.Count}. Overall NOT CHECKED.";return a;}
    private void ShowVariable(VariableRaftRebarPlan.Result r){variablePlanGrid.ItemsSource=r.Bands;variableCoverageGrid.ItemsSource=r.Coverage;variableStatus.Text=r.Status+". "+r.Limitations;}
}
