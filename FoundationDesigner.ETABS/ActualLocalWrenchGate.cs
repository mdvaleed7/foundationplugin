using System.Text.Json;
namespace FoundationDesigner.ETABS;
/// <summary>Recompute signed six-component convergence and independent freebody gate from the exact archived C2
/// diagnostic evidence. This is not a raw CSI extraction or code resistance check. Never credit reinforcement.</summary>
public static class ActualLocalWrenchGate
{
    public const string ReviewedArchiveSha="96032F7770664E9D7745591E66EF7F3976A9C54C0E4E47753D3E7773B68B212D";
    public sealed record Flow(double[] RetainedDatumWrench,double[] OppositeDatumWrench,double[] OppositeResidual,int DualNodes,
        double[]? RetainedGeometricCentroidWrench=null);
    public sealed record Witness(string Family,string Level,string Limit,string RawSha,string FdbSha,double[] GlobalExternalResidual,
        double[] LocalExternalWrench,double[] MaxNodalResidual,double SpringResidual,IReadOnlyDictionary<string,Flow> Flows);
    public sealed record Evidence(string Status,IReadOnlyList<Witness> Witnesses,JsonElement Criteria,string DesignStatus);
    public sealed record ComponentComparison(string Component,double[] Coarse,double[] Fine,double[] AbsoluteChange,bool[] Within);
    public sealed record LevelComparison(string Level,double[] BoundaryWrench,double[] ClosureX,double[] ClosureY,bool[] WithinX,bool[] WithinY);
    public sealed record LimitReport(string Limit,IReadOnlyList<ComponentComparison> Changes,IReadOnlyList<LevelComparison> Closure,bool Within);
    public sealed record Report(string Status,IReadOnlyList<LimitReport> Cases,string DesignStatus);
    static void Need(bool ok,string context){if(!ok)throw new ArgumentException(context);}
    static void Check(double[] x,int size=6)=>Need(x is not null&&x.Length==size&&x.All(double.IsFinite),"Malformed finite signed wrench.");
    static double[] Add(double[] a,double[] b){Check(a);Check(b);return a.Zip(b,(x,y)=>x+y).ToArray();}
    public static double[] TranslateDatumWrench(double[] w,double[] reference)
    {
        Check(w);Check(reference,3);double x=reference[0],y=reference[1],z=reference[2];
        return [w[0],w[1],w[2],w[3]-(y*w[2]-z*w[1]),w[4]-(z*w[0]-x*w[2]),w[5]-(x*w[1]-y*w[0])];
    }
    public static bool[] Within(double[] residual,double[] target,double relative)
    {Check(residual);Check(target);Need(relative is .01 or .02,"Predeclared diagnostic tolerances only.");return residual.Zip(target,(x,y)=>Math.Abs(x)<=Math.Max(.01,relative*Math.Abs(y))).ToArray();}
    static ComponentComparison Compare(string c,double[] a,double[] b){
        Check(a);Check(b);var change=a.Zip(b,(x,y)=>Math.Abs(y-x)).ToArray();return new(c,a,b,change,Within(change,b,.02));
    }
    static bool Equal(double[] a,double[] b,double epsilon=1e-8){Check(a);Check(b);return a.Zip(b,(x,y)=>Math.Abs(x-y)<=epsilon).All(x=>x);}
    public static Report EvaluateExact(string archiveSha,Evidence e)
    {
        Need(string.Equals(archiveSha,ReviewedArchiveSha,StringComparison.OrdinalIgnoreCase),"Only exact reviewed synthetic six-wrench archive supported.");
        Need(e.Status=="SIX_COMPONENT_WRENCH_DIAGNOSTIC_SCOPE_ONLY"&&e.DesignStatus=="NOT_CHECKED"&&e.Witnesses.Count==8,"Wrong reviewed scope.");
        var expected=new[]{("XMain","Coarse"),("XMain","Fine"),("YSide","Coarse"),("YSide","Fine")};
        Need(e.Witnesses.Select(w=>(w.Family,w.Level,w.Limit)).Distinct().Count()==8&&e.Witnesses.Select(w=>w.RawSha).Distinct().Count()==8,"Duplicate witness.");
        Need(e.Witnesses.All(w=>w.RawSha.Length==64&&w.RawSha.All(Uri.IsHexDigit)&&w.FdbSha.Length==64&&w.FdbSha.All(Uri.IsHexDigit)&&
            w.SpringResidual>=0&&double.IsFinite(w.SpringResidual)),"Malformed provenance.");
        var result=new List<LimitReport>();
        foreach(string limit in new[]{"SLS","ULS"}){
            Witness W(string family,string level)=>e.Witnesses.Single(w=>w.Limit==limit&&w.Family==family&&w.Level==level);
            foreach(var (family,level) in expected){
                var w=W(family,level);Check(w.GlobalExternalResidual);Check(w.LocalExternalWrench);Check(w.MaxNodalResidual);
                Need(w.MaxNodalResidual.All(x=>x>=0&&x<=.001),"Native nodal balance failed.");
                Need(w.Flows.Keys.ToHashSet().SetEquals(family=="XMain"?new[]{"main"}:new[]{"lower","upper"}),"Missing actual cut roster.");
                foreach(var f in w.Flows.Values){
                    Check(f.RetainedDatumWrench);Check(f.OppositeDatumWrench);Check(f.OppositeResidual);
                    var residual=Add(f.RetainedDatumWrench,f.OppositeDatumWrench);
                    Need(f.DualNodes>0&&Equal(residual,f.OppositeResidual)&&residual.All(x=>Math.Abs(x)<=.001),"Opposite-cut six-wrench balance failed.");
                }
                if(family=="XMain"){
                    var f=w.Flows["main"];Need(f.RetainedGeometricCentroidWrench is not null&&Equal(TranslateDatumWrench(f.RetainedDatumWrench,[2.158,0,.3]),f.RetainedGeometricCentroidWrench),"Geometric reference mismatch.");
                }
            }
            var closure=new List<LevelComparison>();foreach(var level in new[]{"Coarse","Fine"}){
                var x=W("XMain",level);var y=W("YSide",level);
                Need(x.FdbSha!=y.FdbSha,"Independent family model missing.");
                var boundary=Add(Add(x.Flows["main"].RetainedDatumWrench,y.Flows["lower"].RetainedDatumWrench),y.Flows["upper"].RetainedDatumWrench);
                var cx=Add(boundary,x.LocalExternalWrench);var cy=Add(boundary,y.LocalExternalWrench);
                closure.Add(new(level,boundary,cx,cy,Within(cx,x.LocalExternalWrench,.01),Within(cy,y.LocalExternalWrench,.01)));
            }
            var changes=new List<ComponentComparison>();
            foreach(var (family,key) in new[]{("XMain","main"),("YSide","lower"),("YSide","upper")})
                changes.Add(Compare(key,W(family,"Coarse").Flows[key].RetainedDatumWrench,W(family,"Fine").Flows[key].RetainedDatumWrench));
            changes.Add(Compare("mainGeometricCentroid",W("XMain","Coarse").Flows["main"].RetainedGeometricCentroidWrench!,W("XMain","Fine").Flows["main"].RetainedGeometricCentroidWrench!));
            bool ok=closure.All(c=>c.WithinX.All(x=>x)&&c.WithinY.All(x=>x))&&changes.All(c=>c.Within.All(x=>x));
            result.Add(new(limit,changes,closure,ok));
        }
        return new(result.All(r=>r.Within)?"WRENCH_DIAGNOSTIC_WITHIN_REVIEWED_SCOPE_ONLY":"HOLD_WRENCH_MOMENT_OR_CLOSURE_NONCONVERGENCE",result,"NOT_CHECKED_ACTUAL_REINFORCEMENT_TENSION_FACE_AND_CODE");
    }
}
