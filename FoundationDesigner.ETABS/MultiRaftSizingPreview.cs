namespace FoundationDesigner.ETABS;

/// <summary>Bounded fixed-center, fixed-thickness preliminary raft size search. No nonlinear settlement verdict.</summary>
public static class MultiRaftSizingPreview
{
    public record Bounds(double MinLengthM,double MaxLengthM,double MinWidthM,double MaxWidthM,double IncrementM,double SettlementLimitMm);
    public record Trial(double LengthM,double WidthM,double AreaM2,string Status,string GoverningBearingCase,double? QmaxKpa,
        string GoverningNoUpliftCase,double? QminKpa,string Reason);
    public record Search(Bounds Criteria,IReadOnlyList<Trial> Trials,Trial? Selected,MultiRaftHandoff.Request? SelectedRequest,
        string SettlementStatus,string OverallStatus);
    public static Search Find(MultiRaftHandoff.Request request,Bounds bounds)
    {
        if(bounds is null||new[]{bounds.MinLengthM,bounds.MaxLengthM,bounds.MinWidthM,bounds.MaxWidthM,bounds.IncrementM,bounds.SettlementLimitMm}
            .Any(v=>!double.IsFinite(v)||v<=0)||bounds.MaxLengthM<bounds.MinLengthM||bounds.MaxWidthM<bounds.MinWidthM)
            throw new ArgumentException("Explicit positive sizing bounds, increment and settlement limit required.");
        double nx=(bounds.MaxLengthM-bounds.MinLengthM)/bounds.IncrementM,ny=(bounds.MaxWidthM-bounds.MinWidthM)/bounds.IncrementM;
        if(!double.IsFinite(nx)||!double.IsFinite(ny)||nx>143||ny>143)throw new ArgumentException("Search too broad.");
        int n=(int)Math.Floor(nx+1e-9)+1,m=(int)Math.Floor(ny+1e-9)+1;
        if(n*m>144)throw new ArgumentException("At most 144 distinct trial sizes.");
        _=MultiRaftHandoff.Create(request); // original data must already be qualified as a model-definition request
        var trials=new List<Trial>();Trial? best=null;MultiRaftHandoff.Request? bestRequest=null;
        for(int i=0;i<n;i++)for(int j=0;j<m;j++)
        {
            var g=request.Geometry with{LengthX=bounds.MinLengthM+i*bounds.IncrementM,WidthY=bounds.MinWidthM+j*bounds.IncrementM};
            var candidate=request with{Geometry=g};Trial t;
            try
            {
                var p=MultiRaftHandoff.Create(candidate);
                var sls=p.Cases.Where(c=>c.LimitState=="SLS").ToArray();
                var max=sls.MaxBy(c=>c.RigidQMaxKpa)!;var min=sls.MinBy(c=>c.RigidQMinKpa)!;
                string status=min.RigidQMinKpa<=0?(request.Soil.RequireNoUpliftAtSls?"REVISE_NO_UPLIFT":"REQUIRES_NONLINEAR_CONTACT"):
                    max.RigidQMaxKpa>request.Soil.GrossAllowableKpa?"REVISE_BEARING":"WITHIN_RIGID_PRELIMINARY_SCREEN";
                t=new(g.LengthX,g.WidthY,g.LengthX*g.WidthY,status,max.SourceName,max.RigidQMaxKpa,min.SourceName,min.RigidQMinKpa,
                    "Full-contact rigid linear pressure screen only; actual nonlinear equilibrium, mesh, settlement and ULS design remain NOT CHECKED.");
                if(status=="WITHIN_RIGID_PRELIMINARY_SCREEN"&&(best is null||t.AreaM2<best.AreaM2-1e-9))
                {best=t;bestRequest=candidate;}
            }
            catch(ArgumentException e){t=new(g.LengthX,g.WidthY,g.LengthX*g.WidthY,"INFEASIBLE_GEOMETRY_OR_MESH","",null,"",null,e.Message);}
            trials.Add(t);
        }
        return new(bounds,trials,best,bestRequest,"NOT_CHECKED_REQUIRES_NONLINEAR_SAFE_RESULTS",
            best is null?"NO_QUALIFIED_PRELIMINARY_TRIAL":"PRELIMINARY_ONLY_NOT_APPROVED");
    }
}
