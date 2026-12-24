namespace FoundationDesigner.Core.Meshing;
/// <summary>Compare the same reviewed physical model and case on different actual solved meshes. No design approval.</summary>
public static class MeshConvergence
{
    public sealed record Metric(string Id,string Units,double AbsoluteTolerance,double RelativeTolerance);
    public sealed record Sample(string Id,string Units,double Value);
    public sealed record Run(string PhysicalInputSha256,string ActualMeshSha256,string NativeProductVersion,
        int AnalysisElementCount,bool RequiredCasesFinished,bool SignedEquilibriumVerified,bool MeshReadbackVerified,
        IReadOnlyList<Sample> Values);
    public sealed record Difference(string Id,string Units,double Coarse,double Fine,double AbsoluteError,double? RelativeError,
        double AllowedError,bool Within);
    public sealed record Report(string Status,IReadOnlyList<Difference> Metrics,string Reason);
    private static bool Hash(string s)=>s is {Length:64}&&s.All(Uri.IsHexDigit);
    private static Report Hold(string reason)=>new("NOT_CHECKED",[],reason);
    public static Report Compare(Run a,Run b,IReadOnlyList<Metric> criteria)
    {
        if(a is null||b is null||criteria is null||criteria.Count==0||criteria.Count>8192||
            !Hash(a.PhysicalInputSha256)||!Hash(b.PhysicalInputSha256)||!Hash(a.ActualMeshSha256)||!Hash(b.ActualMeshSha256)||
            !string.Equals(a.PhysicalInputSha256,b.PhysicalInputSha256,StringComparison.OrdinalIgnoreCase)||
            string.Equals(a.ActualMeshSha256,b.ActualMeshSha256,StringComparison.OrdinalIgnoreCase)||
            string.IsNullOrWhiteSpace(a.NativeProductVersion)||a.NativeProductVersion!=b.NativeProductVersion||
            a.AnalysisElementCount<=0||b.AnalysisElementCount<=0||
            !a.RequiredCasesFinished||!b.RequiredCasesFinished||!a.SignedEquilibriumVerified||!b.SignedEquilibriumVerified||
            !a.MeshReadbackVerified||!b.MeshReadbackVerified||a.Values is null||b.Values is null)
            return Hold("Require two distinct verified actual solved meshes, same physical input, host version and cases.");
        if(criteria.Any(c=>c is null||string.IsNullOrWhiteSpace(c.Id)||string.IsNullOrWhiteSpace(c.Units)||
            !double.IsFinite(c.AbsoluteTolerance)||c.AbsoluteTolerance<0||!double.IsFinite(c.RelativeTolerance)||
            c.RelativeTolerance<0||c.RelativeTolerance>1||(c.AbsoluteTolerance==0&&c.RelativeTolerance==0))||
            criteria.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=criteria.Count)
            return Hold("Invalid or duplicate explicit metric criteria.");
        bool Valid(IReadOnlyList<Sample> samples)=>samples.Count==criteria.Count&&
            samples.All(s=>s is not null&&!string.IsNullOrWhiteSpace(s.Id)&&double.IsFinite(s.Value)&&!string.IsNullOrWhiteSpace(s.Units))&&
            samples.Select(s=>s.Id).Distinct(StringComparer.Ordinal).Count()==samples.Count;
        if(!Valid(a.Values)||!Valid(b.Values))return Hold("Missing, duplicate or nonfinite metrics.");
        var am=a.Values.ToDictionary(v=>v.Id,StringComparer.Ordinal);var bm=b.Values.ToDictionary(v=>v.Id,StringComparer.Ordinal);
        var result=new List<Difference>();
        foreach(var c in criteria){
            if(!am.TryGetValue(c.Id,out var x)||!bm.TryGetValue(c.Id,out var y)||x.Units!=c.Units||y.Units!=c.Units)
                return Hold("Metric identities or units differ.");
            double error=Math.Abs(y.Value-x.Value),allowed=Math.Max(c.AbsoluteTolerance,c.RelativeTolerance*Math.Abs(x.Value));
            if(!double.IsFinite(error)||!double.IsFinite(allowed))return Hold("Nonfinite comparison.");
            double? rel=x.Value==0?null:error/Math.Abs(x.Value);
            if(rel.HasValue&&!double.IsFinite(rel.Value))return Hold("Nonfinite relative comparison.");
            result.Add(new(c.Id,c.Units,x.Value,y.Value,error,rel,allowed,error<=allowed));
        }
        return new(result.All(d=>d.Within)?"WITHIN_COMPARISON_ONLY":"HOLD_MESH_NOT_CONVERGED",result.AsReadOnly(),
            "Absolute tolerance and relative-to-first mesh tolerance; all reviewed metrics must pass. Structural design remains separate.");
    }
}
