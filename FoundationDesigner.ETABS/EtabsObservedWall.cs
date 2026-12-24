using FoundationDesigner.Core.Analysis;
using FoundationDesigner.Core.Models;
namespace FoundationDesigner.ETABS;
public static class EtabsObservedWall
{
    public record Geometry(string Area,string Section,string Material,string Pier,double WidthM,IReadOnlyList<EtabsJointLocation> BottomJoints,IReadOnlyList<EtabsJointLocation> UpperJoints,string GeometryEvidence);
    public record Source(string EtabsSourceSha256,EtabsModelSnapshot Model,Geometry Geometry,EtabsReactionImport Reactions,string ReviewedExclusiveTransfer);
    public record NodalCase(string Case,string Classification,IReadOnlyList<ReviewedWallTransfer.Load> Loads,ReviewedWallTransfer.V ForceKn,ReviewedWallTransfer.V MomentAtOriginKnM);
    public static IReadOnlyList<NodalCase> Prepare(Source s)
    {
        if(s is null||s.EtabsSourceSha256 is not {Length:64}||!s.EtabsSourceSha256.All(Uri.IsHexDigit)||s.Model is null||!s.Model.Locked||s.Reactions is null||s.Reactions.Model!=s.Model||s.Geometry is null||
            string.IsNullOrWhiteSpace(s.Geometry.GeometryEvidence)||string.IsNullOrWhiteSpace(s.ReviewedExclusiveTransfer)||s.Geometry.BottomJoints is not {Count:2}||s.Geometry.UpperJoints is not {Count:2}||!double.IsFinite(s.Geometry.WidthM)||s.Geometry.WidthM<=0)
            throw new ArgumentException("Reviewed exact wall topology, source hash, exclusive transfer and locked reactions required.");
        var js=s.Geometry.BottomJoints;if(js.Select(j=>j.JointId).Distinct().Count()!=2||js.Any(j=>!double.IsFinite(j.GlobalXM)||!double.IsFinite(j.GlobalYM)||!double.IsFinite(j.GlobalZM))||js[0].GlobalZM!=js[1].GlobalZM)throw new ArgumentException("Invalid straight wall bottom joints.");
        var rr=s.Reactions.Reactions;if(rr is null||rr.Any(r=>!js.Any(j=>j.JointId==r.Joint)||r.SourceRow.Joint!=r.Joint||r.SourceRow.Element!=r.Joint||!(r.SourceRow.StepType=="Single Value"||string.IsNullOrWhiteSpace(r.SourceRow.StepType))||r.SourceRow.Step!=0||r.SourceRow.Source!=r.SourceDefinition.Name||!r.SourceRow.LocalAxesAreGlobal||!r.SourceRow.VerticalDisplacementRestrained))throw new ArgumentException("Wall joint rows must be actual exclusive concurrent restrained base rows.");
        var (force,length)=s.Model.Units switch{"kN_m_C"=>(1d,1d),"kN_mm_C"=>(1d,.001d),"kN_cm_C"=>(1d,.01d),"N_m_C"=>(.001d,1d),"N_mm_C"=>(.001d,.001d),"N_cm_C"=>(.001d,.01d),_=>throw new ArgumentException("Unsupported source units.")};
        foreach(var r in rr){var a=r.SourceRow;var norm=new[]{-a.F1*force,-a.F2*force,a.F3*force,-a.M1*force*length,-a.M2*force*length,-a.M3*force*length};if(!norm.All(double.IsFinite)||!norm.SequenceEqual(new[]{r.FxKn,r.FyKn,r.FzCompressionKn,r.MxKnM,r.MyKnM,r.MzKnM}))throw new ArgumentException("Raw signed reaction normalization mismatch.");}
        var result=new List<NodalCase>();foreach(var group in rr.GroupBy(r=>r.SourceDefinition)){
            if(group.Count()!=js.Count||group.Select(r=>r.Joint).Distinct().Count()!=js.Count||group.Key.Classification is not (LoadCombinationType.Ultimate or LoadCombinationType.Service))throw new ArgumentException("Incomplete or duplicate wall joint reaction rows.");
            var loads=group.Select(r=>{var j=js.Single(x=>x.JointId==r.Joint);return new ReviewedWallTransfer.Load(new(j.GlobalXM,j.GlobalYM,j.GlobalZM),new(r.FxKn,r.FyKn,-r.FzCompressionKn),new(r.MxKnM,r.MyKnM,r.MzKnM));}).ToArray();
            var f=loads.Aggregate(new ReviewedWallTransfer.V(0,0,0),(a,b)=>a+b.ForceKn);var m=loads.Aggregate(new ReviewedWallTransfer.V(0,0,0),(a,b)=>a+b.MomentKnM+ReviewedWallTransfer.V.Cross(b.PositionM,b.ForceKn));
            if(new[]{f.X,f.Y,f.Z,m.X,m.Y,m.Z}.Any(v=>!double.IsFinite(v)))throw new ArgumentException("Nonfinite wall resultant.");result.Add(new(group.Key.Name,group.Key.Classification==LoadCombinationType.Service?"SLS":"ULS",loads,f,m));
        }
        if(!result.Any(x=>x.Classification=="SLS")||!result.Any(x=>x.Classification=="ULS")||result.Select(x=>(x.Case,x.Classification)).Distinct().Count()!=result.Count)throw new ArgumentException("Incomplete explicit ULS/SLS wall roster.");return result;
    }
}
