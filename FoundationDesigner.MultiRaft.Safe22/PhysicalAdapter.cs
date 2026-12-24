using FoundationDesigner.ETABS;
using SAFEv1;
namespace FoundationDesigner.MultiRaft.Safe22;
internal static partial class Adapter
{
    const string InsertionTable="Area Assignments - Insertion Point",ModelOptionsTable="Analysis Modeling Options";
    static Dictionary<string,string> CreatePhysicalSections(cSapModel model,PhysicalNativeDefinition.Definition p)
    {
        // CSI API option 1 is weight per unit volume. Exact SAFE readback mandatory.
        Ret(model.PropMaterial.SetWeightAndMass(Mat,1,p.UnitWeightKnM3,0),"Physical weight density");double w=0,m=0;Ret(model.PropMaterial.GetWeightAndMass(Mat,ref w,ref m,0),"Read physical weight density");Need(Close(w,p.UnitWeightKnM3)&&m>0&&double.IsFinite(m),"Weight/mass density mismatch.");
        var props=new Dictionary<double,string>();foreach(double t in p.PanelRegions.Select(r=>r.ThicknessM).Distinct().Order()){
            string name="MR_PHYSICAL_"+(props.Count+1).ToString("000");Ret(model.PropArea.SetSlab(name,eSlabType.Mat,eShellType.ShellThick,Mat,t),"Native physical region section");props.Add(t,name);
        }
        return p.PanelRegions.ToDictionary(x=>x.PanelId,x=>props[x.ThicknessM]);
    }
    static void VerifyPhysicalSchema(cSapModel m,string key,int ver,string[] required)
    {
        int v=0,n=0;string[] f=[],lab=[],desc=[],units=[];bool[] imp=[];Ret(m.DatabaseTables.GetAllFieldsInTable(key,ref v,ref n,ref f,ref lab,ref desc,ref units,ref imp),"Read actual schema");Need(v==ver&&n==f.Length&&n==imp.Length&&n==desc.Length&&n==units.Length,"Wrong physical table schema");foreach(var k in required){int i=Array.IndexOf(f,k);Need(i>=0&&imp[i]&&units[i]=="","Required physical schema field mismatch "+k);if(k=="CardinalPt")Need(desc[i].Contains("Bottom",StringComparison.Ordinal),"Bottom cardinal option not observed");}
    }
    static object ApplyPhysicalGeometry(cSapModel model,PhysicalNativeDefinition.Definition p,Dictionary<string,string> panels,Dictionary<string,string> props)
    {
        VerifyPhysicalSchema(model,InsertionTable,2,["UniqueName","CardinalPt"]);VerifyPhysicalSchema(model,ModelOptionsTable,1,["TwoDOnly","RigidDiaTop","IgnoreOffs"]);
        // The common datum is the bottom of every region. Use explicit Bottom cardinal and no point offsets.
        // No table edit is applied if the blank-model default roster is unexpected.
        SafeAlternativeDefinition.TableRows options;try{options=ReadEdit(model,ModelOptionsTable);Need(options.Version==1&&options.Rows==1&&options.Fields.SequenceEqual(new[]{"TwoDOnly","RigidDiaTop","IgnoreOffs"})&&options.Cells.Length==3&&options.Cells[0]=="No"&&options.Cells[1]=="No"&&options.Cells[2] is "Yes" or "No","Unqualified modeling defaults.");options.Cells[2]="No";}catch{model.DatabaseTables.CancelTableEditing();throw;}Apply(model,options);
        SafeAlternativeDefinition.TableRows t;try{t=ReadEdit(model,InsertionTable);var names=ValidatePhysicalInsertion(t,panels.Values,"Middle");t=new(InsertionTable,2,["UniqueName","CardinalPt"],names.Length,names.SelectMany(x=>new[]{x,"Bottom"}).ToArray());}catch{model.DatabaseTables.CancelTableEditing();throw;}Apply(model,t);
        return VerifyPhysicalGeometry(model,p,panels,props);
    }
    static object VerifyPhysicalGeometry(cSapModel model,PhysicalNativeDefinition.Definition p,Dictionary<string,string> panels,Dictionary<string,string> props)
    {
        try{var t=ReadEdit(model,InsertionTable);_=ValidatePhysicalInsertion(t,panels.Values,"Bottom");}finally{model.DatabaseTables.CancelTableEditing();}
        try{var t=ReadEdit(model,ModelOptionsTable);Need(t.Version==1&&t.Rows==1&&t.Fields.SequenceEqual(new[]{"TwoDOnly","RigidDiaTop","IgnoreOffs"})&&t.Cells.SequenceEqual(new[]{"No","No","No"}),"Vertical offsets ignored or model options unexpected.");}finally{model.DatabaseTables.CancelTableEditing();}
        double w=0,m=0;Ret(model.PropMaterial.GetWeightAndMass(Mat,ref w,ref m,0),"Read reviewed concrete density");Need(Close(w,p.UnitWeightKnM3)&&m>0&&double.IsFinite(m),"Mass or weight density changed.");
        double volume=0;foreach(var row in p.PanelRegions){var prop=props[row.PanelId];string actual="",spring="";Ret(model.AreaObj.GetProperty(panels[row.PanelId],ref actual),"Read physical property");Ret(model.AreaObj.GetSpringAssignment(panels[row.PanelId],ref spring),"Read area spring");Need(actual==prop&&spring==Spring,"Physical property/spring readback mismatch.");eSlabType slab=0;eShellType shell=0;string material="",note="",guid="";double thick=0;int color=0;Ret(model.PropArea.GetSlab(prop,ref slab,ref shell,ref material,ref thick,ref color,ref note,ref guid),"Read physical slab");Need(slab==eSlabType.Mat&&shell==eShellType.ShellThick&&material==Mat&&Close(thick,row.ThicknessM),"Physical slab geometry mismatch.");double[] mod=[];Ret(model.PropArea.GetModifiers(prop,ref mod),"Physical property modifiers");Need(mod.Length==10&&mod.All(x=>Close(x,1)),"Physical modifiers not unity.");volume+=row.AreaM2*thick;}
        Need(Close(volume,p.Physical.VolumeM3)&&Close(volume*w,p.Physical.WeightKn),"Independent native physical volume/weight mismatch.");
        return new{status="MODEL_DEFINITION_ONLY",volumeM3=volume,weightKn=volume*w,unitWeightKnM3=w,cardinal="Bottom",ignoreOffsets=false,implicitCaseWeight=0,wallPunching="NOT_CHECKED",actualSolverMass="NOT_CHECKED",physicalRegions=p.PanelRegions};
    }
    static string[] ValidatePhysicalInsertion(SafeAlternativeDefinition.TableRows t,IEnumerable<string> expected,string cardinal){
        var all=expected.ToArray();string[] allowed=["UniqueName","CardinalPt","CoordSys","PointNumber","PointName","Offset1","Offset2","Offset3"];
        Need(t.Version==2&&t.Rows==all.Length&&t.Fields.Distinct().Count()==t.Fields.Length&&t.Fields.All(allowed.Contains)&&t.Fields.Contains("UniqueName")&&t.Fields.Contains("CardinalPt")&&(long)t.Cells.Length==(long)t.Rows*t.Fields.Length,"Unexpected insertion row schema.");
        var names=new List<string>();for(int i=0;i<t.Rows;i++){
            string Val(string key)=>Array.IndexOf(t.Fields,key) is int j&&j>=0?t.Cells[i*t.Fields.Length+j]:"";
            names.Add(Val("UniqueName"));Need(Val("CardinalPt")==cardinal&&string.IsNullOrWhiteSpace(Val("PointNumber"))&&string.IsNullOrWhiteSpace(Val("PointName")),"Explicit per-point insertion offsets unsupported.");
            foreach(string k in new[]{"Offset1","Offset2","Offset3"}){string q=Val(k);Need(string.IsNullOrWhiteSpace(q)||(double.TryParse(q,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double v)&&v==0),"Unexpected nonzero offset");}
        }Need(names.Distinct().Count()==all.Length&&names.ToHashSet().SetEquals(all),"Insertion object roster mismatch");return names.ToArray();
    }
}
