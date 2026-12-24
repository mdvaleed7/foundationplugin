using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using FoundationDesigner.ETABS;
using SAFEv1;
namespace FoundationDesigner.MultiRaft.Safe22;
internal static partial class Adapter
{
    private const string Mat="MR_CONCRETE",Section="MR_RAFT",Spring="MR_COMPRESSION_K3",Rebar="MR_REVIEWED_REBAR";
    internal static object CreateNew(MultiRaftHandoff.Plan p,int pid,long ticks,string fdb,ColumnLoadPreview.Result? alternative=null,PhysicalNativeDefinition.Definition? physical=null,bool preparedBlankQa=false)
    {
        using var proc=Process.GetProcessById(pid);
        Need(proc.Id!=Environment.ProcessId&&proc.ProcessName.Equals("SAFE",StringComparison.OrdinalIgnoreCase)&&
            string.Equals(proc.MainModule?.FileName,Path.Combine(Program.VendorDir,"SAFE.exe"),StringComparison.OrdinalIgnoreCase)&&
            proc.StartTime.ToUniversalTime().Ticks==ticks&&DateTime.UtcNow-proc.StartTime.ToUniversalTime()<TimeSpan.FromHours(3),
            "Require fresh explicitly owned SAFE22 process; no fallback.");
        cHelper helper=new Helper();
        cSapModel model=helper.GetObjectProcess("CSI.SAFE.API.ETABSObject",pid)?.SapModel??throw new InvalidOperationException("Exact SAFE PID not found.");
        string v="";double num=0;Ret(model.GetVersion(ref v,ref num),"GetVersion");
        Need(v.StartsWith("22.",StringComparison.Ordinal)&&Unsaved(model.GetModelFilename(true))&&Unsaved(model.GetModelFilename(false))&&
            !model.GetModelIsLocked()&&model.PointObj.Count()==0&&model.AreaObj.Count()==0&&!File.Exists(fdb),
            "Target must be unused empty unlocked Untitled SAFE22; no existing model is opened.");
        // Exactly one explicitly new blank model. No solver or design API call in this adapter.
        if(preparedBlankQa)
        {
            Need(physical?.LocalOneWayWitness is {Family:"YSide",Level:"Fine"},"Only exact Y-fine QA witness supports prepared blank.");
            int n=0;string[] preparedNames=[];var counts=new List<int>{model.PointObj.Count(),model.AreaObj.Count()};
            Ret(model.FrameObj.GetNameList(ref n,ref preparedNames),"Prepared blank frames");counts.Add(n);
            Ret(model.LinkObj.GetNameList(ref n,ref preparedNames),"Prepared blank links");counts.Add(n);
            Ret(model.TendonObj.GetNameList(ref n,ref preparedNames),"Prepared blank tendons");counts.Add(n);
            Ret(model.RespCombo.GetNameList(ref n,ref preparedNames),"Prepared blank combinations");counts.Add(n);
            Ret(model.PropAreaSpring.GetNameList(ref n,ref preparedNames),"Prepared blank area springs");counts.Add(n);
            Ret(model.PropPointSpring.GetNameList(ref n,ref preparedNames),"Prepared blank point springs");counts.Add(n);
            Ret(model.PropLineSpring.GetNameList(ref n,ref preparedNames),"Prepared blank line springs");counts.Add(n);
            string[] patterns=[],cases=[],keys=[],labels=[];int[] state=[],types=[];bool[] empty=[];
            Ret(model.LoadPatterns.GetNameList(ref n,ref patterns),"Prepared blank load patterns");Need(n==patterns.Length,"Malformed patterns.");
            Ret(model.Analyze.GetCaseStatus(ref n,ref cases,ref state),"Prepared blank status");Need(n==cases.Length&&n==state.Length,"Malformed case status.");
            Ret(model.DatabaseTables.GetAllTables(ref n,ref keys,ref labels,ref types,ref empty),"Prepared blank native metadata");
            Need(n==keys.Length&&n==labels.Length&&n==types.Length&&n==empty.Length,"Malformed native metadata.");
            PreparedBlankQaGuard.Verify(model.GetModelFilename(true),model.GetModelFilename(false),model.GetModelIsLocked(),model.GetPresentUnits().ToString(),counts,patterns,cases,state,keys,types,empty);
            // Recheck exact process and blank immediately before writes; this opt-in diagnostic route never resets.
            Need(proc.StartTime.ToUniversalTime().Ticks==ticks&&model.PointObj.Count()==0&&model.AreaObj.Count()==0&&!model.GetModelIsLocked()&&model.GetModelFilename(true)=="(Untitled)","Prepared blank changed.");
        }
        else { Ret(model.InitializeNewModel(eUnits.kN_m_C),"InitializeNewModel");Ret(model.File.NewBlank(),"NewBlank"); }
        Ret(model.SetPresentUnits(eUnits.kN_m_C),"SetPresentUnits");Need(model.GetPresentUnits()==eUnits.kN_m_C,"Units mismatch.");
        string designCode="";
        Ret(model.DesignConcrete.GetCode(ref designCode),"Read concrete design preference");
        if(designCode is not ("IS 456:2000" or "IS 456-2000"))
        {
            Ret(model.DesignConcrete.SetCode("IS 456:2000"),"Select IS456 design preference");
            Ret(model.DesignConcrete.GetCode(ref designCode),"Read selected concrete design preference");
        }
        Need(designCode is "IS 456:2000" or "IS 456-2000","IS456 code preference not confirmed.");
        var m=p.Request.Material;var g=p.Request.Geometry;double k=p.Request.Soil.StiffnessKnPerM3;
        Ret(model.PropMaterial.SetMaterial(Mat,eMatType.Concrete),"SetMaterial");
        Ret(model.PropMaterial.SetMPIsotropic(Mat,m.ElasticModulusKpa,m.PoissonRatio,m.ThermalCoefficientPerC),"SetMPIsotropic");
        double e=0,nu=0,alpha=0,gs=0;Ret(model.PropMaterial.GetMPIsotropic(Mat,ref e,ref nu,ref alpha,ref gs),"GetMPIsotropic");
        Need(Close(e,m.ElasticModulusKpa)&&Close(nu,m.PoissonRatio)&&Close(alpha,m.ThermalCoefficientPerC),"Elastic property mismatch.");
        double fc=0,fcs=0,ec=0,eu=0,fr=0,di=0;bool light=false;int curve=0,hys=0;
        Ret(model.PropMaterial.GetOConcrete(Mat,ref fc,ref light,ref fcs,ref curve,ref hys,ref ec,ref eu,ref fr,ref di),"Read vendor concrete defaults");
        Ret(model.PropMaterial.SetOConcrete(Mat,1000*m.CompressiveStrengthMpa,light,fcs,curve,hys,ec,eu,fr,di),"Set concrete strength");
        Ret(model.PropMaterial.GetOConcrete(Mat,ref fc,ref light,ref fcs,ref curve,ref hys,ref ec,ref eu,ref fr,ref di),"Read concrete strength");
        Need(Close(fc,1000*m.CompressiveStrengthMpa),"Concrete strength mismatch.");
        // Present units kN,m,C: input strengths and modulus in MPa convert to kPa.
        var grades=p.Request.Grades;
        RaftDesignInputs.Verify(grades,m);
        Ret(model.PropMaterial.SetMaterial(Rebar,eMatType.Rebar),"Create explicit reviewed steel grade material");
        Ret(model.PropMaterial.SetMPUniaxial(Rebar,1000*grades.ElasticSteelMpa,grades.ThermalSteelPerC,0),"Set steel elastic properties");
        double es=0,ats=0;Ret(model.PropMaterial.GetMPUniaxial(Rebar,ref es,ref ats,0),"Read rebar elastic properties");
        Need(Close(es,1000*grades.ElasticSteelMpa)&&Close(ats,grades.ThermalSteelPerC),"Steel elastic property mismatch.");
        double fy=0,fu=0,efy=0,efu=0,hard=0,ult=0;int rc=0,rh=0;bool caltrans=false;
        Ret(model.PropMaterial.GetORebar(Rebar,ref fy,ref fu,ref efy,ref efu,ref rc,ref rh,ref hard,ref ult,ref caltrans,0),"Read vendor initialized steel properties");
        Ret(model.PropMaterial.SetORebar(Rebar,1000*grades.FyMpa,1000*grades.FuMpa,1000*grades.FyMpa,1000*grades.FuMpa,rc,rh,hard,ult,false,0),"Set reviewed nominal steel strengths");
        Ret(model.PropMaterial.GetORebar(Rebar,ref fy,ref fu,ref efy,ref efu,ref rc,ref rh,ref hard,ref ult,ref caltrans,0),"Read steel strengths");
        Need(Close(fy,1000*grades.FyMpa)&&Close(fu,1000*grades.FuMpa),"Rebar nominal strength mismatch.");
        Ret(model.PropArea.SetSlab(Section,eSlabType.Mat,eShellType.ShellThick,Mat,g.Thickness),"Set slab");
        eSlabType slab=0;eShellType shell=0;string material="",note="",guid="";double thick=0;int color=0;
        Ret(model.PropArea.GetSlab(Section,ref slab,ref shell,ref material,ref thick,ref color,ref note,ref guid),"Get slab");
        Need(slab==eSlabType.Mat&&shell==eShellType.ShellThick&&material==Mat&&Close(thick,g.Thickness),"Slab readback mismatch.");
        Ret(model.PropAreaSpring.SetAreaSpringProp(Spring,0,0,k,1),"Set compression-only vertical soil");
        VerifySpring(model,k);
        var physicalSections=physical is null?null:CreatePhysicalSections(model,physical);
        var nodes=new Dictionary<string,string>();var panels=new Dictionary<string,string>();
        foreach(var n in p.Nodes){
            string name="";Ret(model.PointObj.AddCartesian(n.X,n.Y,n.Z,ref name,n.Id,"Global",false,0),"Add point");
            double x=0,y=0,z=0;Ret(model.PointObj.GetCoordCartesian(name,ref x,ref y,ref z),"Read point");
            Need(Close(x,n.X)&&Close(y,n.Y)&&Close(z,n.Z)&&!string.IsNullOrWhiteSpace(name),"Point mismatch.");
            nodes.Add(n.Id,name);
        }
        Need(nodes.Values.Distinct().Count()==nodes.Count,"Merged nodes.");
        foreach(var panel in p.Panels){
            string name="";var expected=panel.NodeIds.Select(id=>nodes[id]).ToArray();var input=expected.ToArray();
            var expectedSection=physicalSections is null?Section:physicalSections[panel.Id];
            Ret(model.AreaObj.AddByPoint(4,ref input,ref name,expectedSection,panel.Id),"Add finite footprint panel");
            Ret(model.AreaObj.SetSpringAssignment(name,Spring),"Set panel soil");
            int n=0;string[] actual=[];string prop="",spring="";
            Ret(model.AreaObj.GetPoints(name,ref n,ref actual),"Read panel");
            Ret(model.AreaObj.GetProperty(name,ref prop),"Read panel section");
            Ret(model.AreaObj.GetSpringAssignment(name,ref spring),"Read panel soil");
            Need(n==4&&actual.Length==4&&expected.ToHashSet().SetEquals(actual)&&prop==expectedSection&&spring==Spring,"Panel geometry, material or soil mismatch.");
            panels.Add(panel.Id,name);
        }
        Need(panels.Values.Distinct().Count()==p.Panels.Count&&model.AreaObj.Count()==p.Panels.Count,"Area count mismatch.");
        var physicalEvidence=physical is null?null:ApplyPhysicalGeometry(model,physical,panels,physicalSections!);
        var stiffEvidence=alternative is not null&&alternative.Options.Zone!=ColumnLoadPreview.StiffZone.None?CreateStiff(model,p,alternative,panels):null;
        var stripEvidence=CreateStrips(model,p,nodes,new NativeStripGrade.Grade(Rebar,fy/1000,fu/1000),grades.FyMpa);
        Need(model.AreaObj.Count()==p.Panels.Count&&model.PointObj.Count()==p.Nodes.Count,"Strip import changed raft mesh object counts.");
        VerifySpring(model,k);
        // Strip geometry and steel/material definitions only. Design-overwrite cover/rebar
        // assignment has not been native-qualified, so it is deliberately not inferred.
        Restrain(nodes[p.GaugeA],[true,true,false,false,false,false]);Restrain(nodes[p.GaugeB],[false,true,false,false,false,false]);
        var nativePoints=new List<SafeAlternativeDefinition.NativePoint>();
        foreach(var c in p.Cases)
        {
            Ret(model.LoadPatterns.Add(c.SafePattern,eLoadPatternType.Other,0,false),"Create already-combined pattern");
            double sw=-1;Ret(model.LoadPatterns.GetSelfWTMultiplier(c.SafePattern,ref sw),"Read selfweight");Need(Close(sw,0),"Implicit selfweight.");
            var actual=new Dictionary<string,double>();
            var selectedAlt=alternative?.Cases.Single(x=>x.SafeCase==c.SafeCase);
            foreach(var load in selectedAlt?.PanelPressures??c.Pressures)
            {
                string a=panels[load.PanelId];
                if(load.DownwardKpa!=0) Ret(model.AreaObj.SetLoadUniform(a,c.SafePattern,load.DownwardKpa,10,true,"Global"),"Set signed finite pressure");
                int n=0;string[] aa=[],ap=[],cs=[];int[] dir=[];double[] values=[];
                Ret(model.AreaObj.GetLoadUniform(a,ref n,ref aa,ref ap,ref cs,ref dir,ref values),"Read signed pressure");
                Need(n>=0&&aa.Length==n&&ap.Length==n&&cs.Length==n&&dir.Length==n&&values.Length==n,"Malformed load readback.");
                int[] hit=Enumerable.Range(0,n).Where(i=>aa[i]==a&&ap[i]==c.SafePattern).ToArray();
                Need(load.DownwardKpa==0?hit.Length==0:hit.Length==1&&dir[hit[0]]==10&&cs[hit[0]]=="Global"&&Close(values[hit[0]],load.DownwardKpa),"Signed pressure mismatch.");
                actual.Add(load.PanelId,hit.Length==0?0:values[hit[0]]);
            }
            double f=p.Panels.Sum(panel=>actual[panel.Id]*panel.AreaM2),
                mx=-p.Panels.Sum(panel=>actual[panel.Id]*panel.AreaM2*(panel.Y-g.CenterY)),
                my=p.Panels.Sum(panel=>actual[panel.Id]*panel.AreaM2*(panel.X-g.CenterX));
            if(selectedAlt is not null)
            {
                foreach(var q in selectedAlt.PointLoads)
                {
                    string name=nodes[q.NodeId];double[] value=[0,0,q.FzKn,q.MxKnM,q.MyKnM,0];
                    Ret(model.PointObj.SetLoadForce(name,c.SafePattern,ref value,true,"Global",eItemType.Objects),"Define point force and moment only");
                    var expected=new SafeAlternativeDefinition.NativePoint(name,c.SafePattern,q.FzKn,q.MxKnM,q.MyKnM,q.PunchingDimensionX,q.PunchingDimensionY,q.IsWallTransfer);
                    ReadPoint(model,expected);
                    nativePoints.Add(expected);
                    f-=q.FzKn;mx+=q.MxKnM+(q.Y-g.CenterY)*q.FzKn;my+=q.MyKnM-(q.X-g.CenterX)*q.FzKn;
                }
            }
            Need(Close(f,c.VerticalDownKn)&&Close(mx,c.MxKnM)&&Close(my,c.MyKnM),"Native applied force/moment balance mismatch.");
            var nl=model.LoadCases.StaticNonlinear;
            Ret(nl.SetCase(c.SafeCase),"Define nonlinear case");Ret(nl.SetInitialCase(c.SafeCase,""),"Independent initial state");
            string[] type=["Load"],pat=[c.SafePattern];double[] fac=[1];
            Ret(nl.SetLoads(c.SafeCase,1,ref type,ref pat,ref fac),"Define factor-one case");
            int count=0,sub=-1;string[] rt=[],rp=[];double[] rf=[];string initial="";eLoadCaseType ct=0;
            Ret(nl.GetLoads(c.SafeCase,ref count,ref rt,ref rp,ref rf),"Read factor-one case");
            Ret(nl.GetInitialCase(c.SafeCase,ref initial),"Read initial state");Ret(model.LoadCases.GetTypeOAPI(c.SafeCase,ref ct,ref sub),"Read nonlinear subtype");
            Need(ct==eLoadCaseType.NonlinearStatic&&sub==1&&count==1&&rt.SequenceEqual(type)&&rp.SequenceEqual(pat)&&rf.SequenceEqual(fac)&&
                (initial==""||initial=="None"),"Wrong nonlinear independent uplift state.");
        }
        object? pointEvidence=nativePoints.Count>0?ApplyPointDimensions(model,nativePoints):null;
        if(alternative is not null&&alternative.Options.Method==ColumnLoadPreview.LoadMethod.PointForceAndMoment)Need(nativePoints.Count==p.Cases.Count*(alternative.Footprints.Count+(physical?.WallRowsPerCase??0)),"Missing native point rows.");
        if(alternative is not null)VerifyFinalAlternative(model,p,alternative,panels,nativePoints,physicalSections);
        if(physical is not null)physicalEvidence=VerifyPhysicalGeometry(model,physical,panels,physicalSections!);
        Ret(model.Analyze.SetRunCaseFlag("",false,true),"Leave ALL analysis cases disabled");
        int nc=0;string[] names=[];bool[] enabled=[];Ret(model.Analyze.GetRunCaseFlag(ref nc,ref names,ref enabled),"Read disabled case flags");
        Need(names.Length==nc&&enabled.Length==nc&&enabled.All(x=>!x),"Unexpected enabled solver case.");
        Ret(model.File.Save(fdb),"Save new isolated model");
        Need(File.Exists(fdb)&&string.Equals(Path.GetFullPath(model.GetModelFilename(true)),fdb,StringComparison.OrdinalIgnoreCase),"New saved fixture mismatch.");
        using var file=File.OpenRead(fdb);
        return new{path=fdb,sha256=Convert.ToHexString(SHA256.HashData(file)),version=v,pid,panels=p.Panels.Count,nodes=p.Nodes.Count,cases=alternative is null?(object)p.Cases:alternative.Cases,
            modelDefinition=alternative is null?"SIGNED FINITE-PATCH VERTICAL LOAD MODEL; local code checks NOT CHECKED":"ALTERNATIVE MODEL DEFINITION ONLY; solver/design NOT CHECKED",alternative,pointEvidence,stiffEvidence,physicalEvidence,
            designStrips=stripEvidence,materialDefinitions=new{grades,selectedNativeCode=designCode,codeAmendmentsQualified=false,concreteFckMpa=fc/1000,rebarFyMpa=fy/1000,rebarFuMpa=fu/1000,rebarEsMpa=es/1000,
                stripReinforcementAssignment="NOT_CHECKED",strength="NOT_CHECKED",crackWidth="NOT_CHECKED"},analysis="NOT_RUN"};
        void Restrain(string name,bool[] flags){bool[] read=[];Ret(model.PointObj.SetRestraint(name,ref flags),"In-plane gauge");Ret(model.PointObj.GetRestraint(name,ref read),"Read gauge");Need(flags.SequenceEqual(read),"Gauge mismatch.");}
    }
    private static object CreateStrips(cSapModel model,MultiRaftHandoff.Plan p,Dictionary<string,string> nodes,NativeStripGrade.Grade selectedGrade,double desiredFyMpa)
    {
        Need(p.DesignStrips.Count>0&&model.GetPresentUnits()==eUnits.kN_m_C,"Expected strip geometry and exact kN,m,C units.");
        var strip=model.DesignConcreteSlab.DesignStrip;
        int oldCount=0;string[] oldNames=[];
        Ret(strip.GetNameList(ref oldCount,ref oldNames),"Read starting design strips");
        Need(oldCount==0&&(oldNames?.Length??0)==0,"New model unexpectedly has strips.");
        const string key="Strip Object Connectivity";
        var db=model.DatabaseTables;
        int ver=0,n=0;string[] fields=[],labels=[],desc=[],units=[];bool[] canImport=[];
        Ret(db.GetAllFieldsInTable(key,ref ver,ref n,ref fields,ref labels,ref desc,ref units,ref canImport),"Read editable strip schema");
        string[] selected=["Name","StartPoint","EndPoint","WStartLeft","WStartRight","WEndLeft","WEndRight","AutoWiden","Layer"];
        Need(ver==1&&n==fields.Length&&units.Length==n&&canImport.Length==n,"Unexpected strip schema.");
        foreach(string field in selected)
        {
            int i=Array.IndexOf(fields,field);
            Need(i>=0&&canImport[i]&&(!field.StartsWith("W",StringComparison.Ordinal)||units[i] is "m" or "mm"),
                "Unimportable strip field or unknown width unit: "+field);
        }
        string Width(string field,double m)
        {
            string unit=units[Array.IndexOf(fields,field)];
            return (unit=="mm"?1000*m:m).ToString("G17",CultureInfo.InvariantCulture);
        }
        var cells=p.DesignStrips.SelectMany(s=>new[]{s.Name,nodes[s.StartNode],nodes[s.EndNode],
            Width("WStartLeft",s.LeftWidthM),Width("WStartRight",s.RightWidthM),
            Width("WEndLeft",s.LeftWidthM),Width("WEndRight",s.RightWidthM),"No",s.Layer}).ToArray();
        int editVer=0,oldRows=0;string[] editFields=[],existing=[];
        int editRc=db.GetTableForEditingArray(key,"",ref editVer,ref editFields,ref oldRows,ref existing);
        int fatal=0,errors=0,warnings=0,info=0;string log="";bool applied=false;
        try
        {
            Need(editRc==0&&editVer==1&&oldRows==0&&selected.All(editFields.Contains),"Expected empty editable v1 strip table.");
            Ret(db.SetTableForEditingArray(key,ref editVer,ref selected,p.DesignStrips.Count,ref cells),"Stage exact A/B strip rows");
            int rcApply=db.ApplyEditedTables(true,ref fatal,ref errors,ref warnings,ref info,ref log);
            applied=true;
            Need(rcApply==0&&fatal==0&&errors==0&&warnings==0,"Native strip import did not return clean status. No save.");
        }
        finally { if(!applied) db.CancelTableEditing(); }
        Ret(strip.GetNameList(ref oldCount,ref oldNames),"Read native strip names");
        Need(oldCount==p.DesignStrips.Count&&oldNames.Length==oldCount&&oldNames.ToHashSet().SetEquals(p.DesignStrips.Select(s=>s.Name)),"Native strip list mismatch.");
        var evidence=new List<object>(); var gradeGeometry=new List<NativeStripGrade.StripGeometry>();
        foreach(var s in p.DesignStrips)
        {
            int type=-1;string[] points=[];double[] xs=[],ys=[],zs=[],lb=[],rb=[],la=[],ra=[];bool[] auto=[];
            Ret(strip.GetDesignStrip_1(s.Name,ref type,ref points,ref xs,ref ys,ref zs,ref lb,ref rb,ref la,ref ra,ref auto),"Read native strip geometry");
            Need(points.SequenceEqual(new[]{nodes[s.StartNode],nodes[s.EndNode]})&&xs.Length==2&&ys.Length==2&&zs.Length==2&&
                lb.Length==2&&rb.Length==2&&la.Length==2&&ra.Length==2&&auto.Length==2&&
                Close(xs[0],s.StartX)&&Close(xs[1],s.EndX)&&Close(ys[0],s.StartY)&&Close(ys[1],s.EndY)&&
                zs.All(z=>Close(z,p.Request.Geometry.ShellZ))&&Close(la[0],s.LeftWidthM)&&Close(ra[0],s.RightWidthM)&&
                Close(lb[1],s.LeftWidthM)&&Close(rb[1],s.RightWidthM)&&auto.All(a=>!a),"Typed strip endpoint/width or auto-widen mismatch.");
            evidence.Add(new{s.Name,s.Layer,s.LeftWidthM,s.RightWidthM,points,xs,ys,zs,typedDesignType=type}); gradeGeometry.Add(new(s.Name,s.Layer,points,xs,ys,zs,lb,rb,la,ra,auto));
        }
        int tv=0,rows=0;string[] requested=[],actualFields=[],data=[];
        Ret(db.GetTableForDisplayArray(key,ref requested,"",ref tv,ref actualFields,ref rows,ref data),"Read native strip layer table");
        int name=Array.IndexOf(actualFields,"Name"),layer=Array.IndexOf(actualFields,"Layer"),start=Array.IndexOf(actualFields,"StartPoint"),end=Array.IndexOf(actualFields,"EndPoint");
        Need(rows==p.DesignStrips.Count&&new[]{name,layer,start,end}.All(i=>i>=0)&&data.LongLength==(long)rows*actualFields.Length,"Missing strip layer evidence.");
        foreach(var s in p.DesignStrips)
        {
            int[] hits=Enumerable.Range(0,rows).Select(i=>i*actualFields.Length).Where(i=>data[i+name]==s.Name).ToArray();
            Need(hits.Length==1&&data[hits[0]+layer]==s.Layer&&data[hits[0]+start]==nodes[s.StartNode]&&data[hits[0]+end]==nodes[s.EndNode],"Native layer or endpoints disagree.");
        }
        object gradeAudit;
        try
        {
            const string gradeKey="Concrete Slab Design Overwrites - Strip Based";
            int gv=0,gn=0;string[] gf=[],gd=[],gw=[];
            Ret(db.GetTableForDisplayArray(gradeKey,ref gw,"",ref gv,ref gf,ref gn,ref gd),"Read actual native A/B strip material table; never edit");
            Need(gn==p.DesignStrips.Count&&gf.Length>0&&(long)gn*gf.Length==gd.LongLength,"Incomplete native strip grade readback");
            var table=new NativeStripGrade.NativeTable(gv,gf,Enumerable.Range(0,gn).Select(i=>gd.Skip(i*gf.Length).Take(gf.Length).ToArray()).ToArray());
            var roster=p.DesignStrips.ToDictionary(s=>s.Name,s=>s.Layer,StringComparer.Ordinal);
            gradeAudit=NativeStripGrade.Audit(table,gradeGeometry,roster,selectedGrade,desiredFyMpa);
        }
        catch(Exception error) when(error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            gradeAudit=new{Status="NOT_CHECKED_NATIVE_STRIP_GRADE_READBACK_UNAVAILABLE",AutomaticWriterVerified=false,SelectedMaterial=selectedGrade.ActualName,Reason=error.Message};
        }

        return new{status="MODEL_DEFINITION_ONLY",typedGeometry=evidence,import=new{fatal,errors,warnings,info},nativeRebarAndCoverAssignment="NOT_CHECKED",stripMaterialGradeReadback=gradeAudit};
    }
    private static void VerifySpring(cSapModel m,double k)
    {
        int v=0,rows=0;string[] req=[],fields=[],values=[];
        Ret(m.DatabaseTables.GetTableForDisplayArray("Spring Property Definitions - Area Springs",ref req,"",ref v,ref fields,ref rows,ref values),"Read spring table");
        int name=Array.IndexOf(fields,"Name"),x=Array.IndexOf(fields,"StiffU1"),y=Array.IndexOf(fields,"StiffU2"),z=Array.IndexOf(fields,"StiffU3"),nonlin=Array.IndexOf(fields,"NonlinOpt3"),opt=Array.IndexOf(fields,"StiffOpt");
        Need(new[]{name,x,y,z,nonlin,opt}.All(i=>i>=0)&&(long)rows*fields.Length==values.LongLength,"Unknown spring schema.");
        int[] hits=Enumerable.Range(0,rows).Select(i=>i*fields.Length).Where(i=>values[i+name]==Spring).ToArray();
        Need(hits.Length==1,"Spring missing/duplicated.");
        int j=hits[0];
        Need(values[j+nonlin]=="Compression Only"&&values[j+opt]=="User"&&Close(N(values[j+x]),0)&&Close(N(values[j+y]),0)&&Close(N(values[j+z]),k),"Spring not compression only or wrong stiffness.");
    }
    private static double N(string s)=>double.Parse(s,CultureInfo.InvariantCulture);
    private static bool Unsaved(string? s)=>string.IsNullOrWhiteSpace(s)||s=="(Untitled)";
    private static bool Close(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=1e-7*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
    private static void Need(bool yes,string reason){if(!yes)throw new InvalidOperationException(reason);}
    private static void Ret(int code,string reason){if(code!=0)throw new InvalidOperationException($"{reason}: SAFE returned {code}.");}
}
