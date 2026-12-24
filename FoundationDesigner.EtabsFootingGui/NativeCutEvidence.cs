using System.IO;
using System.Text.Json;
using System.Security.Cryptography;
using FoundationDesigner.ETABS;

namespace FoundationDesigner.EtabsFootingGui;
internal static class NativeCutEvidence
{
    static string S(JsonElement x,string n)=>x.GetProperty(n).GetString()??throw new ArgumentException("Missing text "+n);
    static double N(JsonElement x,string n)=>x.GetProperty(n).GetDouble();
    static JsonDocument Read(string path,string expected)
    {
        var info=new FileInfo(path);
        if(info.Length<1||info.Length>20_000_000)throw new ArgumentException("Evidence file exceeds bound.");
        byte[] bytes=File.ReadAllBytes(path);
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Exact evidence digest mismatch.");
        var d=JsonDocument.Parse(bytes);Unique(d.RootElement);return d;
    }
    static void Unique(JsonElement x)
    {
        if(x.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in x.EnumerateObject()){if(!names.Add(p.Name))throw new ArgumentException("Duplicate evidence field.");Unique(p.Value);}
        }
        else if(x.ValueKind==JsonValueKind.Array)foreach(var p in x.EnumerateArray())Unique(p);
    }
    static bool Equal(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=1e-8;
    public static object Evaluate(MultiRaftHandoff.Request request,MultiRaftShear.Layout layout,string shellPath,string shellHash,string analysisPath,string analysisHash,string modelHash,ColumnLoadPreview.Result? alternative=null,MultiRaftHandoff.Plan? refinedPlan=null)
    {
        using var s=Read(shellPath,shellHash);using var a=Read(analysisPath,analysisHash);var raw=s.RootElement;var analysis=a.RootElement;
        if(S(raw,"safeVersion")!="22.7.0"||S(raw,"units")!="kN_m_C"||S(raw,"sourceDigestSha256")!=modelHash||
            S(analysis,"scratchFdbSha256")!=modelHash||S(analysis,"status")!="NATIVE_SYNTHETIC_ANALYSIS_VERIFIED")
            throw new ArgumentException("Evidence source/version/units/status mismatch.");
        var p=refinedPlan??MultiRaftHandoff.Create(alternative?.Request??request);var geometry=MultiRaftShear.Create(p,layout);
        var rp=raw.GetProperty("points");var ra=raw.GetProperty("axes");
        if(rp.EnumerateObject().Count()!=p.Nodes.Count||ra.EnumerateObject().Count()!=p.Panels.Count)
            throw new ArgumentException("Exact native mesh roster mismatch.");
        var nodes=p.Nodes.ToDictionary(x=>x.Id);
        foreach(var node in p.Nodes)
        {
            var q=rp.GetProperty(node.Id);
            if(!Equal(node.X,N(q,"x"))||!Equal(node.Y,N(q,"y"))||!Equal(node.Z,N(q,"z")))throw new ArgumentException("Native coordinates mismatch.");
        }
        foreach(var panel in p.Panels)
        {
            var el=ra.GetProperty(panel.Id);
            var matrix=el.GetProperty("transformationMatrixVendorOrder").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
            if(!matrix.SequenceEqual(new double[]{1,0,0,0,1,0,0,0,1})||
                !el.GetProperty("nodeIds").EnumerateArray().Select(x=>x.GetString()).Order().SequenceEqual(panel.NodeIds.Order()))
                throw new ArgumentException("Unsupported native axis transform or connectivity mismatch.");
        }
        var observations=new List<object>();
        foreach(var c in p.Cases.Where(x=>x.LimitState=="ULS"))
        {
            var native=raw.GetProperty("results").EnumerateArray().Single(x=>S(x,"safeCase")==c.SafeCase);
            var result=analysis.GetProperty("result").GetProperty("results").EnumerateArray().Single(x=>S(x,"safeCase")==c.SafeCase);
            if(N(native,"step")!=1||S(native,"state")!="Step"||N(result,"status")!=4||
                S(result,"state")!="Concurrent Step 1"||!Equal(N(result,"expectedUpwardKn"),c.VerticalDownKn)||
                Math.Abs(N(result,"reactionFzKn")-c.VerticalDownKn)>.01)throw new ArgumentException("Exact finished concurrent case/load equilibrium mismatch.");
            var actualLoad=analysis.GetProperty("check").GetProperty("evidence").EnumerateArray().Single(x=>S(x,"c")==c.SafeCase);
            if(!Equal(N(actualLoad,"checkedLoads"),p.Panels.Count)||!Equal(N(actualLoad,"downwardKn"),c.VerticalDownKn)||
                !Equal(N(actualLoad,"appliedMxKnM"),c.MxKnM)||!Equal(N(actualLoad,"appliedMyKnM"),c.MyKnM))
                throw new ArgumentException("Native prescribed loads not matched.");
            var soil=result.GetProperty("nodes").EnumerateArray().ToDictionary(x=>(N(x,"X"),N(x,"Y")),x=>N(x,"compressionKpa"));
            var forces=native.GetProperty("values").EnumerateArray().ToDictionary(x=>(S(x,"element"),S(x,"node")));
            if(soil.Count!=nodes.Count||forces.Count!=p.Panels.Count*4||N(native,"forceRows")!=forces.Count)
                throw new ArgumentException("Incomplete native corner results.");
            var alt=alternative?.Cases.Single(x=>x.SafeCase==c.SafeCase);
            var pressure=(alt?.PanelPressures??c.Pressures).ToDictionary(q=>q.PanelId,q=>q.DownwardKpa);
            var pointForces=alt?.PointLoads.Select(q=>new NativeShellCut.PointApplied(q.Joint,q.X,q.Y,-q.FzKn)).ToArray();
            var cells=p.Panels.Select(panel=> new NativeShellCut.Cell(panel.Id,pressure[panel.Id],panel.NodeIds.Select(id=>{
                var node=nodes[id];var row=forces[(panel.Id,id)];
                if(S(row,"obj")!=panel.Id)throw new ArgumentException("Native object/element mapping mismatch.");
                return new NativeShellCut.Corner(node.X,node.Y,N(row,"V13"),N(row,"V23"),soil[(node.X,node.Y)]);
            }).ToArray())).ToArray();
            observations.Add(new{c.SafeCase,results=geometry.Cuts.Select(q=>NativeShellCut.Integrate(q,cells,pointForces)).ToArray()});
        }
        return new{status="OFFLINE_NATIVE_CUT_EVIDENCE_NOT_DESIGN",modelSha256=modelHash,shellSha256=shellHash,analysisSha256=analysisHash,
            convergence="NOT_CHECKED_SINGLE_MESH",structuralDesign="NOT_CHECKED",observations};
    }
}
