using System.Globalization;
using FoundationDesigner.ETABS;
using SAFEv1;
namespace FoundationDesigner.MultiRaft.Safe22;
internal static partial class Adapter
{
    static SafeAlternativeDefinition.TableShape Schema(cSapModel model,string table)
    {
        int v=0,n=0;string[] keys=[],labels=[],desc=[],units=[];bool[] import=[];
        Ret(model.DatabaseTables.GetAllFieldsInTable(table,ref v,ref n,ref keys,ref labels,ref desc,ref units,ref import),"Read native schema "+table);
        Need(new[]{keys.Length,labels.Length,desc.Length,units.Length,import.Length}.All(x=>x==n),"Malformed schema arrays.");
        var s=new SafeAlternativeDefinition.TableShape(table,v,Enumerable.Range(0,n).Select(i=>new SafeAlternativeDefinition.Field(keys[i],units[i],import[i],desc[i])).ToArray());
        SafeAlternativeDefinition.VerifySchema(s);return s;
    }
    static SafeAlternativeDefinition.TableRows ReadEdit(cSapModel model,string table)
    {
        int v=0,n=0;string[] f=[],cells=[];Ret(model.DatabaseTables.GetTableForEditingArray(table,"",ref v,ref f,ref n,ref cells),"Read exact editable table "+table);
        Need(n>=0&&(long)n*f.Length==cells.LongLength,"Malformed native edit rows.");
        return new(table,v,f,n,cells);
    }
    static void Apply(cSapModel m,SafeAlternativeDefinition.TableRows t)
    {
        int v=t.Version;string[] f=t.Fields,c=t.Cells;bool applied=false;
        try
        {
            Ret(m.DatabaseTables.SetTableForEditingArray(t.Key,ref v,ref f,t.Rows,ref c),"Stage native table "+t.Key);
            int fatal=0,error=0,warn=0,info=0;string log="";
            int rc=m.DatabaseTables.ApplyEditedTables(true,ref fatal,ref error,ref warn,ref info,ref log);applied=true;
            Need(rc==0&&fatal==0&&error==0&&warn==0,"Native table import warning/error; no model save.");
        }
        finally{if(!applied)m.DatabaseTables.CancelTableEditing();}
    }
    static void ReadPoint(cSapModel m,SafeAlternativeDefinition.NativePoint q)
    {
        int n=0;string[] point=[],pat=[],cs=[];int[] step=[];double[] f1=[],f2=[],f3=[],m1=[],m2=[],m3=[];
        Ret(m.PointObj.GetLoadForce(q.Node,ref n,ref point,ref pat,ref step,ref cs,ref f1,ref f2,ref f3,ref m1,ref m2,ref m3,eItemType.Objects),"Read typed point");
        Need(new[]{point.Length,pat.Length,cs.Length,step.Length,f1.Length,f2.Length,f3.Length,m1.Length,m2.Length,m3.Length}.All(x=>x==n),"Malformed point rows.");
        var k=Enumerable.Range(0,n).Where(i=>point[i]==q.Node&&pat[i]==q.Pattern).ToArray();
        Need(k.Length==1&&cs[k[0]]=="Global"&&Close(f1[k[0]],0)&&Close(f2[k[0]],0)&&Close(f3[k[0]],q.Fz)&&
            Close(m1[k[0]],q.Mx)&&Close(m2[k[0]],q.My)&&Close(m3[k[0]],0),"Point readback mismatch or duplicate.");
    }
    static object ApplyPointDimensions(cSapModel model,IReadOnlyList<SafeAlternativeDefinition.NativePoint> points)
    {
        var schema=Schema(model,SafeAlternativeDefinition.PointTable);
        SafeAlternativeDefinition.TableRows table;
        try{table=SafeAlternativeDefinition.SetPointDimensions(ReadEdit(model,schema.Key),points);}
        catch{model.DatabaseTables.CancelTableEditing();throw;}
        Apply(model,table);
        try{SafeAlternativeDefinition.VerifyPointDimensions(ReadEdit(model,schema.Key),points);}
        finally{model.DatabaseTables.CancelTableEditing();}
        foreach(var q in points)ReadPoint(model,q);
        return new{status="MODEL_DEFINITION_ONLY",points,nativeTable=schema.Key,tableVersion=schema.Version};
    }
    static object CreateStiff(cSapModel model,MultiRaftHandoff.Plan p,ColumnLoadPreview.Result alt,Dictionary<string,string> panels)
    {
        const string name="MR_STIFF_FOOTPRINT";
        var schema=Schema(model,SafeAlternativeDefinition.SlabTable);
        SafeAlternativeDefinition.TableRows table;
        try{table=SafeAlternativeDefinition.AppendStiff(ReadEdit(model,schema.Key),Section,name,Guid.NewGuid().ToString("D"));}
        catch{model.DatabaseTables.CancelTableEditing();throw;}
        Apply(model,table);
        try{SafeAlternativeDefinition.VerifyStiff(ReadEdit(model,schema.Key),Section,name);}
        finally{model.DatabaseTables.CancelTableEditing();}
        eSlabType slab=0;eShellType shell=0;string material="",note="",guid="";double thick=0;int color=0;
        Ret(model.PropArea.GetSlab(name,ref slab,ref shell,ref material,ref thick,ref color,ref note,ref guid),"Read native stiff section");
        Need(slab.ToString().Contains("Stiff",StringComparison.OrdinalIgnoreCase)&&shell==eShellType.ShellThick&&material==Mat&&Close(thick,p.Request.Geometry.Thickness),"Native stiff physical property mismatch.");
        var targets=alt.StiffZonePanels.Select(a=>a.Id).ToHashSet();
        Need(targets.Count>0&&targets.Count==alt.StiffZonePanels.Count,"Missing or duplicate stiff footprint panel.");
        foreach(var id in targets)Ret(model.AreaObj.SetProperty(panels[id],name,eItemType.Objects),"Reassign existing shell only");
        Need(model.AreaObj.Count()==p.Panels.Count&&model.PointObj.Count()==p.Nodes.Count,"Stiff assignment changed topology.");
        foreach(var a in p.Panels)
        {
            string section="",spring="";
            Ret(model.AreaObj.GetProperty(panels[a.Id],ref section),"Read all shell properties");
            Ret(model.AreaObj.GetSpringAssignment(panels[a.Id],ref spring),"Read all shell springs");
            Need(section==(targets.Contains(a.Id)?name:Section)&&spring==Spring,"Unexpected shell section or soil change.");
        }
        return new{status="MODEL_DEFINITION_ONLY",section=name,panels=targets.Order().ToArray(),areaM2=p.Panels.Where(a=>targets.Contains(a.Id)).Sum(a=>a.AreaM2),
            shellThicknessM=thick,material,massWeightModifiers="Same native table modifiers 1/1",solverMassStiffness="NOT_CHECKED"};
    }
    static void VerifyFinalAlternative(cSapModel model,MultiRaftHandoff.Plan p,ColumnLoadPreview.Result alt,Dictionary<string,string> panels,
        IReadOnlyList<SafeAlternativeDefinition.NativePoint> points,Dictionary<string,string>? physicalSections=null)
    {
        // Last checks after all database table edits, not just immediately after each typed write.
        if(points.Count>0)
        {
            try{SafeAlternativeDefinition.VerifyPointDimensions(ReadEdit(model,SafeAlternativeDefinition.PointTable),points);}
            finally{model.DatabaseTables.CancelTableEditing();}
            foreach(var q in points)ReadPoint(model,q);
        }
        else
        {
            // The model started blank; do not permit accidental point loads in finite-patch mode.
            try{var t=ReadEdit(model,SafeAlternativeDefinition.PointTable);Need(t.Rows==0,"Unexpected point load in finite-patch model.");}
            finally{model.DatabaseTables.CancelTableEditing();}
        }
        var targets=alt.StiffZonePanels.Select(a=>a.Id).ToHashSet();
        if(targets.Count>0)
        {
            try{SafeAlternativeDefinition.VerifyStiff(ReadEdit(model,SafeAlternativeDefinition.SlabTable),Section,"MR_STIFF_FOOTPRINT");}
            finally{model.DatabaseTables.CancelTableEditing();}
        }
        Need(model.PointObj.Count()==p.Nodes.Count&&model.AreaObj.Count()==p.Panels.Count,"Native topology changed.");
        foreach(var panel in p.Panels)
        {
            string name=panels[panel.Id],prop="",spring="";
            Ret(model.AreaObj.GetProperty(name,ref prop),"Final property readback");Ret(model.AreaObj.GetSpringAssignment(name,ref spring),"Final soil readback");
            Need(prop==(physicalSections is not null?physicalSections[panel.Id]:targets.Contains(panel.Id)?"MR_STIFF_FOOTPRINT":Section)&&spring==Spring,"Final shell material/soil mismatch.");
            int n=0;string[] an=[],ap=[],cs=[];int[] dir=[];double[] value=[];
            Ret(model.AreaObj.GetLoadUniform(name,ref n,ref an,ref ap,ref cs,ref dir,ref value),"Final signed area load");
            Need(new[]{an.Length,ap.Length,cs.Length,dir.Length,value.Length}.All(x=>x==n),"Malformed area pressure readback.");
            foreach(var c in p.Cases)
            {
                double expected=alt.Cases.Single(x=>x.SafeCase==c.SafeCase).PanelPressures.Single(x=>x.PanelId==panel.Id).DownwardKpa;
                var h=Enumerable.Range(0,n).Where(i=>an[i]==name&&ap[i]==c.SafePattern).ToArray();
                Need(expected==0?h.Length==0:h.Length==1&&dir[h[0]]==10&&cs[h[0]]=="Global"&&Close(value[h[0]],expected),"Final load-path mismatch; no save.");
            }
        }
        foreach(var c in p.Cases)
        {
            var nl=model.LoadCases.StaticNonlinear;int count=0,sub=-1;string[] rt=[],rp=[];double[] rf=[];string initial="";eLoadCaseType ct=0;
            Ret(nl.GetLoads(c.SafeCase,ref count,ref rt,ref rp,ref rf),"Final factor-one nonlinear load");
            Ret(nl.GetInitialCase(c.SafeCase,ref initial),"Final initial state");Ret(model.LoadCases.GetTypeOAPI(c.SafeCase,ref ct,ref sub),"Final nonlinear subtype");
            Need(ct==eLoadCaseType.NonlinearStatic&&sub==1&&count==1&&rt.SequenceEqual(new[]{"Load"})&&rp.SequenceEqual(new[]{c.SafePattern})&&rf.SequenceEqual(new[]{1d})&&
                (initial==""||initial=="None"),"Final case roster/factor/subtype mismatch.");
        }
        VerifySpring(model,p.Request.Soil.StiffnessKnPerM3);
    }
}
