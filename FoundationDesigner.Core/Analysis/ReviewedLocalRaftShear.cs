namespace FoundationDesigner.Core.Analysis;

/// <summary>Reviewed local band arithmetic only. Existing whole-width SAFE recovery cannot be used as its demand.</summary>
public static class ReviewedLocalRaftShear
{
    public record Bar(string Id,double TransverseCenterMm,double DiameterMm,double ClearFaceCoverMm,
        double BehindCoverMm,bool DevelopedAtCut);
    public record Band(string Id,string Axis,string TensionFace,double ThicknessMm,double FromMm,double ToMm,
        double FckMpa,double FyMpa,double ReviewedMinimumClearSpacingMm,double ReviewedMaximumCenterSpacingMm,
        IReadOnlyList<Bar> Bars,string LayerDrawingEvidence,string DevelopmentEvidence,bool SolidPrismaticReviewed);
    public record LocalDemand(string BandId,string UlsCase,string State,string ModelSha256,double CutDistanceFromFaceMm,
        double RecoveredSignedKn,double IndependentExternalDownKn,double IndependentSoilUpKn,double SignedOtherBoundaryDownKn,
        bool ExactLocalWidthVerified,bool MeshConverged,bool OtherBoundaryFlowsVerified,string ResultEvidence,string FreeBodyEvidence,string Classification="UNREVIEWED",bool TensionFaceVerified=false);
    public record Result(string Status,string Reason,double? Dmm=null,double? AsMm2=null,double? PtPercent=null,
        double? VuKn=null,double? TauMpa=null,double? CapacityMpa=null,double? Utilization=null);

    public static Result Evaluate(Band b,LocalDemand q,Is456RaftSectionChecks.OneWayReference reference)
    {
        Result NC(string why)=>new("NOT_CHECKED",why);
        bool Fin(double x)=>double.IsFinite(x);
        bool Pos(double x)=>Fin(x)&&x>0;
        if(b is null||q is null||reference is null||!b.SolidPrismaticReviewed||string.IsNullOrWhiteSpace(b.Id)||
            b.Axis is not ("X" or "Y")||b.TensionFace is not ("Top" or "Bottom")||!Pos(b.ThicknessMm)||b.ThicknessMm<300||
            !Fin(b.FromMm)||!Fin(b.ToMm)||b.ToMm<=b.FromMm||b.FckMpa!=30||b.FyMpa is not (415 or 500)||
            !Pos(b.ReviewedMinimumClearSpacingMm)||!Pos(b.ReviewedMaximumCenterSpacingMm)||
            string.IsNullOrWhiteSpace(b.LayerDrawingEvidence)||string.IsNullOrWhiteSpace(b.DevelopmentEvidence)||b.Bars is null||b.Bars.Count<2)
            return NC("Explicit bounded M30 local band and reviewed real bar-layer drawing/development/spacing required.");
        var bars=b.Bars.OrderBy(r=>r?.TransverseCenterMm??double.NaN).ToArray();
        if(bars.Any(r=>r is null||string.IsNullOrWhiteSpace(r.Id)||!r.DevelopedAtCut||!Fin(r.TransverseCenterMm)||!Pos(r.DiameterMm)||
            r.DiameterMm>b.ThicknessMm/8||!Fin(r.ClearFaceCoverMm)||r.ClearFaceCoverMm<Math.Max(50,r.DiameterMm)||
            !Fin(r.BehindCoverMm)||r.BehindCoverMm<0||r.TransverseCenterMm-r.DiameterMm/2<b.FromMm||
            r.TransverseCenterMm+r.DiameterMm/2>b.ToMm)||bars.Select(r=>r.Id).Distinct().Count()!=bars.Length)
            return NC("Duplicate, unsupported, nondeveloped or partially intersecting bar; no automatic allocation across a band edge.");
        for(int i=1;i<bars.Length;i++){
            double pitch=bars[i].TransverseCenterMm-bars[i-1].TransverseCenterMm;
            if(pitch-(bars[i].DiameterMm+bars[i-1].DiameterMm)/2<b.ReviewedMinimumClearSpacingMm-1e-8||pitch>b.ReviewedMaximumCenterSpacingMm+1e-8)
                return NC("Bar arrangement violates reviewer-specified spacing bounds.");
        }
        if(bars[0].TransverseCenterMm-b.FromMm>b.ReviewedMaximumCenterSpacingMm||b.ToMm-bars[^1].TransverseCenterMm>b.ReviewedMaximumCenterSpacingMm)return NC("Bar-band edge coverage not reviewed.");
        // Bounded coplanar same-diameter layer. No mixed-depth weighted centroid shortcut for a d cut.
        var first=bars[0];
        if(bars.Any(r=>r.DiameterMm!=first.DiameterMm||r.ClearFaceCoverMm!=first.ClearFaceCoverMm||r.BehindCoverMm!=first.BehindCoverMm))
            return NC("Mixed diameter or depth requires separately reviewed section and cut geometry.");
        double d=b.ThicknessMm-first.ClearFaceCoverMm-first.BehindCoverMm-first.DiameterMm/2;
        double width=b.ToMm-b.FromMm;double a=bars.Length*Math.PI*first.DiameterMm*first.DiameterMm/4,pt=100*a/(width*d);
        if(!Pos(d)||!Pos(a)||!Pos(pt)||q.BandId!=b.Id||string.IsNullOrWhiteSpace(q.UlsCase)||q.State!="Concurrent Step 1"||q.Classification!="ULS"||!q.TensionFaceVerified||
            q.ModelSha256 is not {Length:64}||!q.ModelSha256.All(Uri.IsHexDigit)||!Fin(q.CutDistanceFromFaceMm)||Math.Abs(q.CutDistanceFromFaceMm-d)>.001||
            !Fin(q.RecoveredSignedKn)||!Fin(q.IndependentExternalDownKn)||!Fin(q.IndependentSoilUpKn)||q.IndependentSoilUpKn<0||!Fin(q.SignedOtherBoundaryDownKn)||
            !q.ExactLocalWidthVerified||!q.MeshConverged||!q.OtherBoundaryFlowsVerified||string.IsNullOrWhiteSpace(q.ResultEvidence)||string.IsNullOrWhiteSpace(q.FreeBodyEvidence))
            return NC("Exact local band concurrent ULS demand, actual d, mesh convergence and side boundary flow evidence required; whole-width cuts are not local demand.");
        double net=q.IndependentExternalDownKn-q.IndependentSoilUpKn+q.SignedOtherBoundaryDownKn;
        if(!Fin(net)||Math.Abs(q.RecoveredSignedKn-net)>Math.Max(.01,.01*Math.Abs(net)))return NC("Concurrent local free-body equilibrium does not balance.");
        // Same reviewed conservative M30 scalar only; do not infer undistributed standard tables.
        if(reference.ReviewedFckMpa!=30||reference.ReviewedLowerPtPercent!=.5||reference.ConcreteShearMpa!=.5||reference.MaximumBeamShearMpa!=3.5||
            !reference.ActualTensionBarsQualify||string.IsNullOrWhiteSpace(reference.DocumentedReference)||pt<.5)
            return NC("Only existing reviewed M30 scalar with actual developed pt>=0.50% supported.");
        double v=Math.Abs(q.RecoveredSignedKn),tau=v*1000/(width*d),capacity=Math.Min(reference.ConcreteShearMpa,.5*reference.MaximumBeamShearMpa);
        if(!Fin(tau))return NC("Nonfinite stress.");
        return new(tau>capacity?"FAIL_LOCAL_SECTION":"WITHIN_LOCAL_SECTION_ONLY",
            tau>capacity?"Revise section/depth and reanalyse; no unvalidated shear-link sizing.":"Single reviewed local section only, not punching, crack, anchorage or overall raft approval.",d,a,pt,v,tau,capacity,tau/capacity);
    }
}
