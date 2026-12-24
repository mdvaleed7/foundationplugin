using System.Globalization;
namespace FoundationDesigner.ETABS;

/// <summary>SAFE22.7 trial band table mapping. Geometry/cover refer to the native datum; transition detailing and final design remain unqualified.</summary>
public static class NativeRaftBandTables
{
    public const string Material="MR_REVIEWED_REBAR";
    public record Request(VariableRaftRebarPlan.AutomaticRequest Plan,string NativeBarSize,double NativeBarDiameterM,double NativeBarAreaM2,
        string NativeMaterial,double NativeFyMpa);
    public record Result(string Status,VariableRaftRebarPlan.Result Plan,SafeAlternativeDefinition.TableRows Geometry,SafeAlternativeDefinition.TableRows Assignments,string OverallDesign,string NativeLayerReadbackStatus,string LayerQualificationNote);
    static readonly string[] G=["Name","X1","Y1","X2","Y2","VertOffset","WidthLeft","WidthRight","Layer","GUID"];
    static readonly string[] A=["Name","RebarSize","Material","BarNumType","TotalBars","MaxSpacing"];
    static void Need([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool ok,string why){if(!ok)throw new ArgumentException(why);}
    static bool Near(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=1e-8*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
    static string F(double v)=>v.ToString("G17",CultureInfo.InvariantCulture);
    public static Result Prepare(Request r)
    {
        Need(r is not null&&r.Plan is not null&&r.NativeMaterial==Material&&r.NativeBarSize=="16"&&Near(r.NativeBarDiameterM,.016)&&double.IsFinite(r.NativeBarAreaM2)&&Math.Abs(r.NativeBarAreaM2-Math.PI*.016*.016/4)<=1e-7,"Require reviewed SAFE native T16 catalogue and exact material; no assumed bar sizes.");
        Need(Near(r.NativeFyMpa,r.Plan.Physical.Columns.Original.Grades.FyMpa),"Native steel strength differs from physical reviewed grade.");
        var a=VariableRaftRebarPlan.Automatic(r.Plan);
        Need(a.Plan is not null&&a.UnresolvedBands.Count==0&&a.Plan.Coverage.All(x=>x.Status=="GEOMETRY_COVERED_ONLY"),"Incomplete geometry: native placement held.");
        var p=a.Plan!;
        Need(p.NativePreview.All(x=>Near(x.DiameterM,r.NativeBarDiameterM)&&Near(x.NominalSpacingM,(x.WidthLeftM+x.WidthRightM)/x.NominalBarCount)),"Native diameter/spacing differs from regional trial.");
        var g=p.NativePreview.SelectMany(x=>new[]{x.Name,F(x.X1),F(x.Y1),F(x.X2),F(x.Y2),F(x.VertOffsetM),F(x.WidthLeftM),F(x.WidthRightM),x.Axis=="X"?"A":"B",""}).ToArray();
        var rows=p.NativePreview.SelectMany(x=>new[]{x.Name,r.NativeBarSize,r.NativeMaterial,"Total Bars",x.NominalBarCount.ToString(CultureInfo.InvariantCulture),F(x.NominalSpacingM)}).ToArray();
        return new("TRIAL_NATIVE_TABLE_PLAN_ONLY",p,new(NativeProvidedRebarReview.GeometryTable,2,G,p.NativePreview.Count,g),new(NativeProvidedRebarReview.AssignmentsTable,1,A,p.NativePreview.Count,rows),"NOT_CHECKED","NOT_CHECKED_NATIVE_LAYER_READBACK_REQUIRED",
            "Layer values in these planned rows are requests only. Authentic SAFE22.7 text can import Layer A as Other without warnings. Require actual native readback and independent qualification.");
    }
    public static void VerifySchema(SafeAlternativeDefinition.TableShape schema,bool geometry)
    {
        var f=geometry?G:A;var expectedKey=geometry?NativeProvidedRebarReview.GeometryTable:NativeProvidedRebarReview.AssignmentsTable;
        Need(schema.Key==expectedKey&&schema.Version==(geometry?2:1)&&schema.Fields.Select(x=>x.Key).ToHashSet().SetEquals(f)&&schema.Fields.Count==f.Length,"Unqualified native rebar schema.");
        foreach(var x in schema.Fields){string units=(geometry&&x.Key is "X1" or "Y1" or "X2" or "Y2" or "VertOffset" or "WidthLeft" or "WidthRight")||(!geometry&&x.Key=="MaxSpacing")?"m":"";
            Need(x.Importable&&x.Units==units,"Noneditable/wrong-unit field "+x.Key);}
        if(!geometry)Need(schema.Fields.Single(x=>x.Key=="BarNumType").Description.Contains("Total Bars",StringComparison.Ordinal),"Native Total Bars enum not confirmed.");
    }
    public static void VerifyRows(SafeAlternativeDefinition.TableRows expected,SafeAlternativeDefinition.TableRows actual)
    {
        Need(actual.Key==expected.Key&&actual.Version==expected.Version&&actual.Rows==expected.Rows&&actual.Fields.SequenceEqual(expected.Fields)&&actual.Cells.Length==actual.Rows*actual.Fields.Length,"Unexpected native rebar roster.");
        var actualNames=Enumerable.Range(0,actual.Rows).ToDictionary(i=>actual.Cells[i*actual.Fields.Length],i=>i);
        for(int i=0;i<expected.Rows;i++){
            Need(actualNames.ContainsKey(expected.Cells[i*expected.Fields.Length]),"Missing native band.");
            int j=actualNames[expected.Cells[i*expected.Fields.Length]];
            for(int c=0;c<expected.Fields.Length;c++){
                string name=expected.Fields[c],v=expected.Cells[i*expected.Fields.Length+c],r=actual.Cells[j*actual.Fields.Length+c];
                if(name=="GUID"){Need(string.IsNullOrEmpty(r)||Guid.TryParse(r,out _),"Unexpected native band GUID");continue;}
                if(name is "X1" or "Y1" or "X2" or "Y2" or "VertOffset" or "WidthLeft" or "WidthRight" or "TotalBars" or "MaxSpacing"){
                    Need(double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double u)&&double.TryParse(r,NumberStyles.Float,CultureInfo.InvariantCulture,out double t)&&Near(u,t),"Native numeric assignment mismatch: "+name);}
                else Need(v==r,"Native rebar assignment mismatch: "+name);
            }
        }
    }
}
