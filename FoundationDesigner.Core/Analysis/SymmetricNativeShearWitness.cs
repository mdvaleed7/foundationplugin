using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;

namespace FoundationDesigner.Core.Analysis;

/// <summary>
/// Offline replay ONLY for the exact 4 x 2 m, nu=0, symmetric thin-shell Winkler synthetic benchmark.
/// SHA binding protects integrity of the provided archives, not their authorship. Never emits a
/// ReviewedLocalRaftShear.LocalDemand; actual raft and code design remain NOT_CHECKED.
/// </summary>
public static class SymmetricNativeShearWitness
{
    public const string Scope = "SYMMETRIC_THIN_SHELL_WINKLER_SYNTHETIC_ONLY";
    public const string Design = "NOT_CHECKED";
    private const string Case = "QA_WK_NONLINEAR";
    private const double D = 25000000d*.4*.4*.4/12, K=20000, Xcut=2.492;
    public record Archive(string Folder,string PlanSha,string RawSha,string SolvedFdbSha);
    public record Oracle(double CenterPressureKpa,double EdgePressureKpa,double LocalShearKn,double FullShearKn);
    public record Cut(double WidthM,double LeftOnLeftKn,double RightOnRightKn,double RightFreeBodyKn,double OracleKn,double MaxRelativeError);
    public record Mesh(string Scope,string MeshName,string Status,string DesignStatus,string SolvedFdbSha,string RawSha,int Nodes,int Panels,
        double TotalSoilKn,double MaxNodeResidualKn,double MaxSpringError,double MaxYPressureVariation,double MaxOraclePressureError,Cut Finite,Cut Full);
    public record Pair(string Scope,string Status,string DesignStatus,Mesh Coarse,Mesh Fine,double MaxMeshChange);
    static void Need(bool ok,string reason){if(!ok)throw new ArgumentException(reason);}
    static bool Fin(params double[] a)=>a.All(double.IsFinite);
    static bool Near(double a,double b,double eps=1e-8)=>Fin(a,b)&&Math.Abs(a-b)<=eps;
    static double Rel(double a,double b)=>Math.Abs(a-b)/Math.Max(Math.Abs(b),1e-10);

    public static Oracle AnalyticalReference()=>SolveOracle().Result;
    private static (Oracle Result,Func<double,double> Pressure) SolveOracle()
    {
        double alpha=Math.Pow(K/(4*D),.25);
        double[] Basis(double t,int n)=>new[]{1d,-1d}.SelectMany(s=>{
            var r=new Complex(s*alpha,alpha);var z=Complex.Pow(r,n)*Complex.Exp(r*t);return new[]{z.Real,z.Imaginary};}).ToArray();
        var M=new[]{Basis(0,1).Append(0d).ToArray(),Basis(0,3).Append(25/D).ToArray(),Basis(2,2).Append(0d).ToArray(),Basis(2,3).Append(0d).ToArray()};
        for(int i=0;i<4;i++){
            int j=Enumerable.Range(i,4-i).MaxBy(j=>Math.Abs(M[j][i]));
            (M[i],M[j])=(M[j],M[i]);double pivot=M[i][i];Need(Math.Abs(pivot)>1e-20,"Independent beam reference singular.");
            for(int c=0;c<5;c++)M[i][c]/=pivot;
            for(j=0;j<4;j++)if(i!=j){double f=M[j][i];for(int c=0;c<5;c++)M[j][c]-=f*M[i][c];}
        }
        var coeff=M.Select(r=>r[4]).ToArray();
        double F(double t,int n)=>Basis(t,n).Zip(coeff,(a,b)=>a*b).Sum();
        Need(Near(F(0,1),0)&&Near(D*F(0,3),25)&&Near(F(2,2),0)&&Near(F(2,3),0),"Independent beam boundary residual.");
        double shear=-D*F(Xcut-2,3);
        return (new(10+K*F(0,0),10+K*F(2,0),shear,2*shear),t=>10+K*F(Math.Abs(t-2),0));
    }
    static byte[] CheckedBytes(string path,string expected,long max)
    {
        Need(expected is {Length:64}&&expected.All(Uri.IsHexDigit),"An explicit SHA-256 is required.");
        using var file=File.OpenRead(path);Need(file.Length>0&&file.Length<=max,"Evidence file size out of bound.");
        var bytes=new byte[(int)file.Length];file.ReadExactly(bytes);
        Need(Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected,StringComparison.OrdinalIgnoreCase),"Evidence SHA mismatch: "+Path.GetFileName(path));
        return bytes;
    }
    static JsonDocument Read(string file,string sha,long max=16*1024*1024){
        var b=CheckedBytes(file,sha,max);
        var span=b.AsMemory();if(b.Length>=3&&b[0]==0xef&&b[1]==0xbb&&b[2]==0xbf)span=span[3..];
        var doc=JsonDocument.Parse(span); RejectDuplicates(doc.RootElement);return doc;
    }
    static void RejectDuplicates(JsonElement j){
        if(j.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var p in j.EnumerateObject()){Need(seen.Add(p.Name),"Duplicate JSON property.");RejectDuplicates(p.Value);}}
        else if(j.ValueKind==JsonValueKind.Array)foreach(var a in j.EnumerateArray())RejectDuplicates(a);
    }
    static string S(JsonElement e,string k)=>e.GetProperty(k).GetString()??throw new ArgumentException("Null string "+k);
    static double N(JsonElement e,string k){double x=e.GetProperty(k).GetDouble();Need(double.IsFinite(x),"Nonfinite "+k);return x;}
    static int I(JsonElement e,string k)=>e.GetProperty(k).GetInt32();
    static bool B(JsonElement e,string k)=>e.GetProperty(k).GetBoolean();
    static double[] Numbers(JsonElement a){var r=a.EnumerateArray().Select(v=>v.GetDouble()).ToArray();Need(Fin(r),"Nonfinite result array.");return r;}
    static string[] Strings(JsonElement a)=>a.EnumerateArray().Select(v=>v.GetString()??throw new ArgumentException("Null result row.")).ToArray();
    static bool SamePath(string a,string b)=>Path.GetFullPath(a).Equals(Path.GetFullPath(b),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    static (double[] X,double[] Y,double H) Geometry(string mesh){
        double h=mesh switch{"coarse"=>.125,"fine"=>.0625,_=>throw new ArgumentException("Require exact coarse/fine mesh identifier.")};
        double delta=h/2,mir=4-Xcut;double[] mandatory=[0,mir-delta,mir,mir+delta,2,Xcut-delta,Xcut,Xcut+delta,4];
        var x=new List<double>{0};
        for(int j=0;j<mandatory.Length-1;j++){double a=mandatory[j],b=mandatory[j+1];int n=(int)Math.Ceiling((b-a)/h-1e-9);for(int i=1;i<=n;i++)x.Add(i==n?b:a+(b-a)*i/n);}
        var y=new List<double>{0};for(int i=0;i<(int)(2/h);i++)y.Add((i+.5)*h);y.Add(2);
        return(x.ToArray(),y.ToArray(),h);
    }
    record Rows(Dictionary<(string Elm,string Point),double[]> Values,HashSet<(string Type,double Num)> Tokens);
    static Rows ParseRows(JsonElement e,bool area){
        int n=I(e,"n"); Need(n>0&&n<=40000,"Unexpected result row count.");
        string[] elm=Strings(e.GetProperty("elm")),obj=Strings(e.GetProperty("obj")),lc=Strings(e.GetProperty("lc")),
            st=Strings(e.GetProperty("stepType")),pt=area?Strings(e.GetProperty("point")):Enumerable.Repeat("",n).ToArray();
        double[] sn=Numbers(e.GetProperty("stepNum"));
        var val=new[]{"f1","f2","f3","m1","m2","m3"}.Select(k=>Numbers(e.GetProperty(k))).ToArray();
        Need(new[]{elm.Length,obj.Length,lc.Length,st.Length,pt.Length,sn.Length}.Concat(val.Select(a=>a.Length)).All(c=>c==n),"Missing result array rows.");
        Need(lc.All(s=>s==Case),"Unexpected output case.");
        var r=new Dictionary<(string,string),Dictionary<(string,double),double[]>>();
        var tokens=new HashSet<(string,double)>();
        for(int i=0;i<n;i++){
            var key=(elm[i],pt[i]);var token=(st[i],sn[i]);tokens.Add(token);
            if(!r.TryGetValue(key,out var d))r[key]=d=new();
            Need(d.TryAdd(token,val.Select(a=>a[i]).ToArray()),"Duplicate element/joint/time row.");
        }
        bool one=tokens.Count==1&&tokens.Single().Item1 is ("Step" or "Last" or "");
        bool identicalEnvelope=tokens.Count==2&&tokens.Select(t=>t.Item1).ToHashSet().SetEquals(new[]{"Min","Max"});
        Need(one||identicalEnvelope,"Ambiguous result steps; exact final state not established.");
        var result=new Dictionary<(string,string),double[]>();
        foreach(var (k,d) in r){
            Need(tokens.SetEquals(d.Keys),"Missing result step at one point.");
            var first=d.First().Value;Need(d.Values.All(v=>v.SequenceEqual(first)),"Unequal min/max envelope.");
            result.Add(k,first);
        }
        return new(result,tokens);
    }
    record Inc(int I,int J,double Fz);
    static Mesh ReplayOne(Archive a)
    {
        string folder=Path.GetFullPath(a.Folder);string fdb=Path.Combine(folder,"SYNTH_WINKLER_4X2_NOT_FOR_CONSTRUCTION.FDB");
        _=CheckedBytes(fdb,a.SolvedFdbSha,16*1024*1024);
        using var pdoc=Read(Path.Combine(folder,"fixture-plan-readback.json"),a.PlanSha);
        using var rdoc=Read(Path.Combine(folder,"native-joint-forces.json"),a.RawSha);
        var p=pdoc.RootElement;var raw=rdoc.RootElement;var native=p.GetProperty("native");
        string mesh=S(p,"mesh");
        Need(S(native,"case")==Case&&S(raw,"case")==Case&&S(raw,"unit")=="kN_m_C"&&B(raw,"finished")&&B(raw,"selectionRestored"),
            "Wrong case, units or locked finished result metadata.");
        Need(S(raw,"sha").Equals(a.SolvedFdbSha,StringComparison.OrdinalIgnoreCase)&&SamePath(S(raw,"path"),fdb)&&SamePath(S(native,"path"),fdb),"Raw/native path or FDB digest mismatch.");
        Need(Near(N(p,"materialE_kPa"),25e6)&&Near(N(p,"poisson"),0)&&Near(N(p,"slabThicknessM"),.4)&&Near(N(p,"soilK_kNm3"),20000)
            &&Near(N(p,"uniformDown_kPa"),10)&&Near(N(p,"centralLineDown_kN"),100)&&Near(N(p,"expectedTotalDown_kN"),180)&&Near(N(p,"cutX"),Xcut),
            "Unsupported physical scope. Only this exact symmetric analytical fixture.");
        var (x,y,h)=Geometry(mesh);var px=Numbers(p.GetProperty("x"));var py=Numbers(p.GetProperty("y"));
        Need(px.Length==x.Length&&py.Length==y.Length&&px.Zip(x,(a,b)=>Near(a,b)).All(z=>z)&&py.Zip(y,(a,b)=>Near(a,b)).All(z=>z)
            &&Near(N(p,"maxPanelSizeM"),h)&&I(p,"nodes")==x.Length*y.Length&&I(p,"panels")== (x.Length-1)*(y.Length-1),"Plan must equal deterministic witness geometry.");
        Need((x.Length-1)*(y.Length-1)<=4096,"Panel cap.");
        var ys=Numbers(p.GetProperty("localY"));Need(ys.Length==2&&Near(ys[0],.5)&&Near(ys[1],1.5),"Wrong finite span.");
        int ix=Array.FindIndex(x,t=>Near(t,Xcut)),jc=Array.FindIndex(x,t=>Near(t,2));
        Need(ix>0&&jc>0&&Near(x[ix+1]-x[ix],x[ix]-x[ix-1]),"Exact cut station/soil half ownership not established.");
        double Lo(double[] axis,int i)=>i==0?axis[0]:(axis[i-1]+axis[i])/2;
        double Hi(double[] axis,int i)=>i==axis.Length-1?axis[^1]:(axis[i]+axis[i+1])/2;
        double Width(double[] axis,int i)=>Hi(axis,i)-Lo(axis,i);
        var J=Enumerable.Range(0,y.Length).Where(j=>Lo(y,j)>=.5-1e-10&&Hi(y,j)<=1.5+1e-10).ToArray();
        Need(J.Length>0&&Near(Lo(y,J[0]),.5)&&Near(Hi(y,J[^1]),1.5)&&Near(J.Sum(j=>Width(y,j)),1),"Cut endpoints not whole dual tributaries.");
        var actualNodes=new Dictionary<(int,int),string>();var byId=new Dictionary<string,(int,int)>(StringComparer.Ordinal);
        foreach(var prop in raw.GetProperty("coords").EnumerateObject()){
            var z=Numbers(prop.Value);Need(z.Length==3&&Near(z[2],0),"Nonplanar or malformed node.");
            int i=Array.FindIndex(x,t=>Near(t,z[0],1e-7)),j=Array.FindIndex(y,t=>Near(t,z[1],1e-7));
            Need(i>=0&&j>=0&&actualNodes.TryAdd((i,j),prop.Name)&&byId.TryAdd(prop.Name,(i,j)),"Extra node or duplicate coordinate.");
        }
        Need(actualNodes.Count==x.Length*y.Length,"Incomplete analysis mesh.");
        string At(int i,int j)=>actualNodes[(i,j)];
        var f=ParseRows(raw.GetProperty("area"),true);var r=ParseRows(raw.GetProperty("react"),false);var u=ParseRows(raw.GetProperty("displacement"),false);
        Need(f.Tokens.SetEquals(r.Tokens)&&f.Tokens.SetEquals(u.Tokens),"Case-step correlation fails.");
        Need(r.Values.Count==byId.Count&&u.Values.Count==byId.Count&&byId.Keys.All(n=>r.Values.ContainsKey((n,""))&&u.Values.ContainsKey((n,""))),"Missing actual soil/displacement nodes.");
        var R=byId.Keys.ToDictionary(n=>n,n=>r.Values[(n,"")][2],StringComparer.Ordinal);
        Need(R.Values.All(v=>v>=-1e-8),"Tensile soil or sign error.");
        var inc=byId.Keys.ToDictionary(n=>n,n=>new List<Inc>(),StringComparer.Ordinal);
        var panels=new HashSet<(int,int)>();var seen=new HashSet<(string,string)>();
        foreach(var prop in raw.GetProperty("connectivity").EnumerateObject()){
            var n=Strings(prop.Value);Need(n.Length==4&&n.Distinct().Count()==4&&n.All(byId.ContainsKey),"Unsupported actual element.");
            var coords=n.Select(k=>byId[k]).ToArray();int i=coords.Min(t=>t.Item1),j=coords.Min(t=>t.Item2);
            Need(i<x.Length-1&&j<y.Length-1&&coords.ToHashSet().SetEquals(new[]{(i,j),(i+1,j),(i+1,j+1),(i,j+1)})&&panels.Add((i,j)),
                "Actual area nonconforming, duplicated or missing.");
            foreach(var node in n){var key=(prop.Name,node);Need(f.Values.TryGetValue(key,out var val)&&seen.Add(key),"Missing or duplicate element nodal force.");inc[node].Add(new(i,j,val![2]));}
        }
        Need(panels.Count==(x.Length-1)*(y.Length-1)&&seen.SetEquals(f.Values.Keys),"Incomplete native elemental-force roster.");
        var (analytic,Pressure)=SolveOracle();
        double maxEq=0,maxSpring=0,maxY=0,maxPressure=0;
        foreach(var (n,t) in byId){
            int i=t.Item1,j=t.Item2;double tributary=Width(x,i)*Width(y,j),P=i==jc?-50*Width(y,j):0;
            maxEq=Math.Max(maxEq,Math.Abs(inc[n].Sum(v=>v.Fz)-(R[n]+P)));
            maxSpring=Math.Max(maxSpring,Rel(R[n],Math.Max(-u.Values[(n,"")][2],0)*K*tributary));
            maxPressure=Math.Max(maxPressure,Rel(R[n]/tributary,Pressure(x[i])));
        }
        for(int i=0;i<x.Length;i++){
            var pr=Enumerable.Range(0,y.Length).Select(j=>R[At(i,j)]/(Width(x,i)*Width(y,j))).ToArray();
            double mean=pr.Select((v,j)=>v*Width(y,j)).Sum()/2;
            maxY=Math.Max(maxY,pr.Max(v=>Rel(v,mean)));
        }
        double total=R.Values.Sum();
        Need(Rel(total,180)<=.002&&Rel(byId.Sum(a=>R[a.Key]*x[a.Value.Item1]),360)<=.002&&Rel(byId.Sum(a=>R[a.Key]*y[a.Value.Item2]),180)<=.002,
            "Global force/moment equilibrium fails.");
        Need(maxEq<=.01&&maxSpring<=.02&&maxY<=.02&&maxPressure<=.02,"Nodal equilibrium, soil partition, y-symmetry or pressure reference fails.");
        Cut Recover(int[] js){
            double width=js.Sum(j=>Width(y,j)),Left=0,Right=0,soilCut=0;
            foreach(int j in js){
                string n=At(ix,j);double l=inc[n].Where(q=>q.I<ix).Sum(q=>q.Fz),rr=inc[n].Where(q=>q.I>=ix).Sum(q=>q.Fz);
                Need(inc[n].Any(q=>q.I<ix)&&inc[n].Any(q=>q.I>=ix)&&Math.Abs(l+rr-R[n])<=.01,"One-sided joint-force balance fails.");
                // Equal adjacent physical x cell widths, same y tributary and verified spring/displacement -> exact nodal soil half share for this scope.
                Left+=l-R[n]/2;Right+=rr-R[n]/2;soilCut+=R[n]/2;
            }
            double soil=soilCut+Enumerable.Range(ix+1,x.Length-ix-1).Sum(i=>js.Sum(j=>R[At(i,j)]));
            double free=10*(4-Xcut)*width-soil,oracle=analytic.LocalShearKn*width;
            double err=new[]{Rel(Right,oracle),Rel(-Left,oracle),Rel(free,oracle),Rel(Right,free),Rel(-Left,free)}.Max();
            return new(width,Left,Right,free,oracle,err);
        }
        var finite=Recover(J);var full=Recover(Enumerable.Range(0,y.Length).ToArray());
        return new(Scope,mesh,Math.Max(finite.MaxRelativeError,full.MaxRelativeError)<=.02?"SINGLE_MESH_SYMMETRIC_DEMAND_WITHIN":"HOLD_DEMAND",Design,
            a.SolvedFdbSha,a.RawSha,byId.Count,panels.Count,total,maxEq,maxSpring,maxY,maxPressure,finite,full);
    }

    public static Pair ReplayPair(Archive coarse,Archive fine)
    {
        Need(!SamePath(coarse.Folder,fine.Folder)&&!coarse.SolvedFdbSha.Equals(fine.SolvedFdbSha,StringComparison.OrdinalIgnoreCase)
            &&!coarse.RawSha.Equals(fine.RawSha,StringComparison.OrdinalIgnoreCase),"Distinct native QA evidence required.");
        var a=ReplayOne(coarse);var b=ReplayOne(fine);
        Need(a.MeshName=="coarse"&&b.MeshName=="fine"&&b.Panels>a.Panels,"Exact coarse/fine witness pair required.");
        double Change(Cut x,Cut y)=>new[]{Rel(y.LeftOnLeftKn,x.LeftOnLeftKn),Rel(y.RightOnRightKn,x.RightOnRightKn),Rel(y.RightFreeBodyKn,x.RightFreeBodyKn)}.Max();
        double mesh=Math.Max(Change(a.Finite,b.Finite),Change(a.Full,b.Full));
        return new(Scope,a.Status=="SINGLE_MESH_SYMMETRIC_DEMAND_WITHIN"&&b.Status=="SINGLE_MESH_SYMMETRIC_DEMAND_WITHIN"&&mesh<=.02
            ?"TWO_MESH_SYMMETRIC_DEMAND_WITHIN":"HOLD_CONVERGENCE_OR_DEMAND",Design,a,b,mesh);
    }
}
