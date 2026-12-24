using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using FoundationDesigner.ETABS;
namespace FoundationDesigner.EtabsFootingGui;
internal static class NativeAlignedEvidence
{
    static string S(JsonElement j,string k)=>j.GetProperty(k).GetString()??throw new ArgumentException("Missing "+k);
    static double N(JsonElement j,string k)=>j.GetProperty(k).GetDouble();
    static bool EQ(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<1e-8;
    static JsonDocument Read(string file,string sha)
    {
        var bytes=File.ReadAllBytes(file);
        if(bytes.Length==0||bytes.Length>20_000_000||Convert.ToHexString(SHA256.HashData(bytes))!=sha)throw new ArgumentException("Evidence file SHA/size mismatch.");
        return JsonDocument.Parse(bytes);
    }
    public static object Evaluate(SafeAlternativeDefinition.Manifest manifest,string rawFile,string rawSha,string analysisFile,string analysisSha,string modelSha)
    {
        var layout=manifest.ShearMeshLayout??throw new ArgumentException("Exact reviewed mesh layout required.");
        var definition=SafeAlternativeDefinition.Prepare(manifest);var p=definition.Mesh;var cuts=MultiRaftShear.Create(p,layout).Cuts;
        using var raw=Read(rawFile,rawSha);using var aa=Read(analysisFile,analysisSha);
        var r=raw.RootElement;var a=aa.RootElement;
        if(S(r,"status")!="READ_ONLY_NATIVE_JOINT_FORCE_EVIDENCE"||S(r,"sourceSha256")!=modelSha||S(r,"units")!="kN_m_C"||
            S(a,"scratchFdbSha256")!=modelSha||S(a,"status")!="NATIVE_SYNTHETIC_ANALYSIS_VERIFIED")
            throw new ArgumentException("Native analysis/result source mismatch.");
        var rp=r.GetProperty("points");var geom=r.GetProperty("geometry");
        if(rp.EnumerateObject().Count()!=p.Nodes.Count||geom.EnumerateObject().Count()!=p.Panels.Count)throw new ArgumentException("Native mesh roster mismatch.");
        foreach(var n in p.Nodes)
        {
            var q=rp.GetProperty(n.Id);var axes=q.GetProperty("axes").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
            if(!EQ(N(q,"x"),n.X)||!EQ(N(q,"y"),n.Y)||!EQ(N(q,"z"),n.Z)||axes.Length!=9||
                !axes.Zip(new double[]{1,0,0,0,1,0,0,0,1},EQ).All(x=>x))throw new ArgumentException("Joint geometry/axes mismatch.");
        }
        foreach(var cell in p.Panels)
            if(!geom.GetProperty(cell.Id).EnumerateArray().Select(x=>x.GetString()).Order().SequenceEqual(cell.NodeIds.Order()))
                throw new ArgumentException("Native element corner connectivity mismatch.");
        var observations=new List<object>();
        foreach(var c in definition.Loads.Cases.Where(x=>x.LimitState=="ULS"))
        {
            var native=r.GetProperty("cases").EnumerateArray().Single(x=>S(x,"safeCase")==c.SafeCase);
            var result=a.GetProperty("result").GetProperty("results").EnumerateArray().Single(x=>S(x,"safeCase")==c.SafeCase);
            if(N(native,"step")!=1||N(result,"status")!=4||S(result,"state")!="Concurrent Step 1"||
                !EQ(N(result,"expectedUpwardKn"),c.DownKn)||Math.Abs(N(result,"reactionFzKn")-c.DownKn)>.01)
                throw new ArgumentException("Exact concurrent completed case mismatch.");
            var reaction=native.GetProperty("reactions").EnumerateArray().ToDictionary(x=>S(x,"node"),x=>N(x,"F3"));
            var force=native.GetProperty("values").EnumerateArray().ToDictionary(x=>(S(x,"element"),S(x,"node")));
                        // Vendor display JSON rounds binary-coordinate representation (e.g. -0.8260000000000001 to -0.826).
            // Join only unique 8-decimal coordinates; corroborate actual absolute difference <1e-8.
            (double,double) Key(double x,double y)=>(Math.Round(x,8),Math.Round(y,8));
            var soil=result.GetProperty("nodes").EnumerateArray().ToDictionary(x=>Key(N(x,"X"),N(x,"Y")));
            if(reaction.Count!=p.Nodes.Count||force.Count!=p.Panels.Count*4||soil.Count!=p.Nodes.Count||Math.Abs(reaction.Values.Sum()-c.DownKn)>.01)
                throw new ArgumentException("Native element force/reaction/soil roster or global equilibrium mismatch.");
                        var nodes=p.Nodes.Select(n=>{
                var v=soil[Key(n.X,n.Y)];if(!EQ(n.X,N(v,"X"))||!EQ(n.Y,N(v,"Y")))throw new ArgumentException("Soil result coordinate mismatch.");
                return new NativeMeshAlignedCut.Node(n.Id,n.X,n.Y,N(v,"compressionKpa"),reaction[n.Id]);
            }).ToArray();
            var pressure=c.PanelPressures.ToDictionary(q=>q.PanelId,q=>q.DownwardKpa);
            var cells=p.Panels.Select(panel=>new NativeMeshAlignedCut.Cell(panel.Id,pressure[panel.Id],panel.NodeIds.Select(id=>{
                var f=force[(panel.Id,id)];if(S(f,"obj")!=panel.Id)throw new ArgumentException("Native element/object mismatch.");
                return new NativeMeshAlignedCut.Corner(id,N(f,"F3"));
            }).ToArray())).ToArray();
            var points=c.PointLoads.Select(q=>new NativeShellCut.PointApplied(q.Joint,q.X,q.Y,-q.FzKn)).ToArray();
            observations.Add(new{c.SafeCase,results=cuts.Select(cut=>new{cutId=cut.Id,cut,comparison=NativeMeshAlignedCut.Integrate(cut,nodes,cells,points)}).ToArray()});
        }
        return new{status="SINGLE_MESH_ALIGNED_DIAGNOSTIC",modelSha256=modelSha,rawSha256=rawSha,analysisSha256=analysisSha,observations,
            meshConvergence="NOT_CHECKED",structuralDesign="NOT_CHECKED"};
    }
}
