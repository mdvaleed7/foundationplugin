using System.Diagnostics;
using System.Security.Cryptography;
using FoundationDesigner.ETABS;
using SAFEv1;
namespace FoundationDesigner.MultiRaft.Safe22;
internal static class ProvidedRebarReader
{
    static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
    static void Ret(int rc,string why)=>Need(rc==0,why+" SAFE rc="+rc);
    static string Hash(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));
    internal static object Read(NativeProvidedRebarReview.Request q,int pid,long ticks){
        Need(Path.IsPathFullyQualified(q.ModelPath)&&Path.GetExtension(q.ModelPath).Equals(".FDB",StringComparison.OrdinalIgnoreCase)&&File.Exists(q.ModelPath)&&Hash(q.ModelPath).Equals(q.ModelSha256,StringComparison.OrdinalIgnoreCase),"Exact saved reviewed SAFE FDB and hash required.");
        using var proc=Process.GetProcessById(pid);Need(proc.StartTime.ToUniversalTime().Ticks==ticks&&string.Equals(proc.MainModule?.FileName,Path.Combine(Program.VendorDir,"SAFE.exe"),StringComparison.OrdinalIgnoreCase),"Exact native PID/start/executable mismatch.");
        var m=((cHelper)new Helper()).GetObjectProcess("CSI.SAFE.API.ETABSObject",pid)?.SapModel??throw new InvalidOperationException("Explicit process bind failed.");
        void Guard()=>Need(Path.GetFullPath(m.GetModelFilename(true)).Equals(Path.GetFullPath(q.ModelPath),StringComparison.OrdinalIgnoreCase)&&Hash(q.ModelPath).Equals(q.ModelSha256,StringComparison.OrdinalIgnoreCase)&&m.GetModelIsLocked()==q.Locked&&m.GetPresentUnits()==eUnits.kN_m_C,"Model path/hash/lock/units mismatch; no native changes.");Guard();
        string version="",code="";double dummy=0;Ret(m.GetVersion(ref version,ref dummy),"Version");Ret(m.DesignConcrete.GetCode(ref code),"Design code");Need(version=="22.7.0","Exact verified SAFE version required.");
        int n=0;string[] areas=[];Ret(m.AreaObj.GetNameList(ref n,ref areas),"Uniform area identity");Need(n==1&&areas.SequenceEqual(new[]{q.UniformAreaId}),"Only the one uniform slab area benchmark is supported; multi-region reinforcement evidence remains NOT CHECKED.");
        string section="",material="",note="",guid="";double thickness=0;int color=0;eSlabType slab=0; eShellType shell=0;Ret(m.AreaObj.GetProperty(q.UniformAreaId,ref section),"Read area section");Ret(m.PropArea.GetSlab(section,ref slab,ref shell,ref material,ref thickness,ref color,ref note,ref guid),"Read actual slab thickness");Need(slab==eSlabType.Mat&&shell==eShellType.ShellThick,"Require physical thick-shell mat.");
        string[] pts=[];Ret(m.AreaObj.GetPoints(q.UniformAreaId,ref n,ref pts),"Read slab corners");Need(n==4&&pts.Length==4,"Require rectangular slab corners");var coords=pts.Select(p=>{double x=0,y=0,z0=0;Ret(m.PointObj.GetCoordCartesian(p,ref x,ref y,ref z0,"Global"),"Read datum");return (x,y,z0);}).ToArray();Need(coords.All(p=>double.IsFinite(p.x)&&double.IsFinite(p.y)&&double.IsFinite(p.z0)&&Math.Abs(p.z0-coords[0].z0)<1e-8)&&coords.Select(p=>p.x).Distinct().Count()==2&&coords.Select(p=>p.y).Distinct().Count()==2&&coords.Distinct().Count()==4,"Not a uniform axis-aligned rectangular datum.");
        // Exact displayed row: Middle cardinal, one area, no explicit point offset rows.
        int v=0,rows=0;string[] req=[],f=[],cells=[];Ret(m.DatabaseTables.GetTableForDisplayArray("Area Assignments - Insertion Point",ref req,"",ref v,ref f,ref rows,ref cells),"Read insertion point");Need(v==2&&rows==1&&f.SequenceEqual(new[]{"UniqueName","CardinalPt"})&&cells.SequenceEqual(new[]{q.UniformAreaId,"Middle"}),"Unqualified physical insertion or explicit offsets.");
        eMatType mt=0;Ret(m.PropMaterial.GetMaterial(q.Material,ref mt,ref color,ref note,ref guid),"Read actual steel material");Need(mt==eMatType.Rebar,"Not native rebar material");double fy=0,fu=0,efy=0,efu=0,hard=0,ult=0;int rt=0,rh=0;bool cal=false;Ret(m.PropMaterial.GetORebar(q.Material,ref fy,ref fu,ref efy,ref efu,ref rt,ref rh,ref hard,ref ult,ref cal,0),"Read nominal steel grade");
        double area=0,dia=0;Ret(m.PropRebar.GetRebarProps(q.BarSizeName,ref area,ref dia),"Read actual native bar size/diameter");
        var tables=new[]{NativeProvidedRebarReview.GeometryTable,NativeProvidedRebarReview.AssignmentsTable,NativeProvidedRebarReview.PreferencesTable,NativeProvidedRebarReview.StripTable}.Select(key=>ReadTable(m,key)).ToArray();Guard();
        var e=new NativeProvidedRebarReview.Evidence(q.ModelSha256,version,"kN_m_C",code,q.Locked,q.UniformAreaId,thickness,coords[0].z0,"Middle",true,q.Material,fy/1000,dia,area,tables,coords.Min(p=>p.x),coords.Max(p=>p.x),coords.Min(p=>p.y),coords.Max(p=>p.y));
        return new {status="READ_ONLY_NATIVE_PROVIDED_REBAR",evidence=e,review=NativeProvidedRebarReview.Verify(q,e),unchanged=true};
    }
    static NativeProvidedRebarReview.Table ReadTable(cSapModel m,string key){int v=0,n=0;string[] f=[],labels=[],desc=[],units=[];bool[] imp=[];Ret(m.DatabaseTables.GetAllFieldsInTable(key,ref v,ref n,ref f,ref labels,ref desc,ref units,ref imp),"Read exact table schema");Need(n==f.Length&&n==units.Length&&f.Distinct().Count()==n,"Malformed table metadata");int ver=0,rows=0;string[] req=[],actual=[],cells=[];Ret(m.DatabaseTables.GetTableForDisplayArray(key,ref req,"",ref ver,ref actual,ref rows,ref cells),"Read provided reinforcement table");Need(ver==v&&actual.All(f.Contains)&&rows>=0&&(long)cells.Length==(long)rows*actual.Length,"Native table schema mismatch");return new(key,ver,rows,actual,cells,f.Zip(units,(a,b)=>(a,b)).ToDictionary(x=>x.a,x=>x.b));}
}
