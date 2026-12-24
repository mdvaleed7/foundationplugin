using FoundationDesigner.Core.Analysis;

namespace FoundationDesigner.ETABS;

/// <summary>Offline geometric extraction plan and reviewed signed one-way sectional comparison.
/// No automatic SAFE result mapping, code-design certification, or punching capacity claim.</summary>
public static class MultiRaftShear
{
    public record Layer(string Axis,string Face,double CoverMm,double BehindCoverMm,double DiameterMm,int DevelopedBars);
    public record Layout(IReadOnlyList<Layer> Layers,string ReviewedGeometryEvidence,bool SolidPrismaticNoOpeningsReviewed);
    public record Cut(string Id,string Joint,string Axis,string Side,string Face,double Dmm,double X0,double Y0,double X1,double Y1,
        double WidthM,bool GeometryEligible,string Status,string EvidenceRequired);
    public record Perimeter(string Joint,string Face,double Dmm,double X0,double Y0,double X1,double Y1,double B0m,
        bool GeometryEligible,string Status);
    public record ExtractionPlan(IReadOnlyList<Cut> Cuts,IReadOnlyList<Perimeter> Punching);
    public record Segment(double FromM,double ToM,double QFromKnPerM,double QToKnPerM);
    public record Demand(string CutId,string SafeCase,string Step,string Units,string ModelSha256,string SourceEvidence,
        string IndependentFreeBodyEvidence,bool Finished,bool MeshConverged,bool UnaveragedAxesTransformed,
        IReadOnlyList<Segment> Segments,double SignedFreeBodyKn);
    public record Comparison(string Status,string Reason,double? VuKn=null,double? TauMpa=null,double? CapacityMpa=null,double? Utilization=null);

    public static ExtractionPlan Create(MultiRaftHandoff.Plan p,Layout layout)
    {
        var g=p.Request.Geometry;
        if(layout is null||layout.Layers is null||layout.Layers.Count!=4||string.IsNullOrWhiteSpace(layout.ReviewedGeometryEvidence)
            ||layout.Layers.Any(l=>l is null||l.Axis is not ("X" or "Y")||l.Face is not ("Top" or "Bottom")||
            !double.IsFinite(l.CoverMm)||l.CoverMm<Math.Max(50,l.DiameterMm)||!double.IsFinite(l.BehindCoverMm)||l.BehindCoverMm<0||
            !double.IsFinite(l.DiameterMm)||l.DiameterMm<=0||l.DiameterMm>g.Thickness*1000/8||l.DevelopedBars<=0)||
            layout.Layers.Select(l=>(l.Axis,l.Face)).Distinct().Count()!=4)
            throw new ArgumentException("Explicit reviewed X/Y top/bottom bar layers required.");
        double D(Layer l)=>g.Thickness*1000-l.CoverMm-l.BehindCoverMm-l.DiameterMm/2;
        if(layout.Layers.Any(l=>D(l)<=0))throw new ArgumentException("Layer outside slab.");
        foreach(var face in new[]{"Top","Bottom"})
        {
            var a=layout.Layers.Single(l=>l.Axis=="X"&&l.Face==face);
            var b=layout.Layers.Single(l=>l.Axis=="Y"&&l.Face==face);
            double ca=a.CoverMm+a.BehindCoverMm+a.DiameterMm/2,cb=b.CoverMm+b.BehindCoverMm+b.DiameterMm/2;
            if(Math.Abs(ca-cb)<(a.DiameterMm+b.DiameterMm)/2-1e-9)throw new ArgumentException("Orthogonal bar layers overlap.");
        }
        foreach(var axis in new[]{"X","Y"})
        foreach(var otherAxis in new[]{"X","Y"})
        {
            var a=layout.Layers.Single(l=>l.Axis==axis&&l.Face=="Top");
            var b=layout.Layers.Single(l=>l.Axis==otherAxis&&l.Face=="Bottom");
            if(D(a)+D(b)<g.Thickness*1000+(a.DiameterMm+b.DiameterMm)/2-1e-9)throw new ArgumentException("Top and bottom layers overlap.");
        }
        double x0=g.CenterX-g.LengthX/2,x1=g.CenterX+g.LengthX/2,y0=g.CenterY-g.WidthY/2,y1=g.CenterY+g.WidthY/2;
        var footprints=p.Request.Footprints.Select(f=>{
            var j=p.Request.Source.Joints.Single(j=>j.JointId==f.JointId);
            return (Id:f.JointId,L:(f.ReferenceX??j.GlobalXM)-f.LengthX/2,R:(f.ReferenceX??j.GlobalXM)+f.LengthX/2,B:(f.ReferenceY??j.GlobalYM)-f.WidthY/2,T:(f.ReferenceY??j.GlobalYM)+f.WidthY/2);
        }).ToArray();
        var cuts=new List<Cut>();var punching=new List<Perimeter>();
        foreach(var f in footprints)
        {
            foreach(var layer in layout.Layers)
            foreach(var side in new[]{"Minus","Plus"})
            {
                bool x=layer.Axis=="X",minus=side=="Minus"; double d=D(layer),offset=(minus?-1:1)*d/1000;
                double station=(x?(minus?f.L:f.R):(minus?f.B:f.T))+offset;
                bool interior=x?station>x0&&station<x1:station>y0&&station<y1;
                bool crosses=footprints.Any(o=>o.Id!=f.Id&&(x?station>=o.L&&station<=o.R:station>=o.B&&station<=o.T));
                bool eligible=layout.SolidPrismaticNoOpeningsReviewed&&interior&&!crosses;
                cuts.Add(new($"{f.Id}:{layer.Axis}:{side}:{layer.Face}",f.Id,layer.Axis,side,layer.Face,d,
                    x?station:x0,x?y0:station,x?station:x1,x?y1:station,x?g.WidthY:g.LengthX,eligible,"NOT_CHECKED",
                    eligible?"Exact full-width line at d; split at all shell boundaries; verified signed coincident ULS + independent free body; no strip maxima."
                    :"Edge, intersecting support, or solid geometry review missing."));
            }
            foreach(var face in new[]{"Top","Bottom"})
            {
                // Nominal two-direction mean depth; reviewer must confirm appropriate effective punching depth.
                double d=layout.Layers.Where(l=>l.Face==face).Average(D),h=d/2000;
                bool inside=f.L-h>x0&&f.R+h<x1&&f.B-h>y0&&f.T+h<y1;
                bool overlaps=footprints.Any(o=>o.Id!=f.Id&&f.L-h<=o.R+h&&f.R+h>=o.L-h&&f.B-h<=o.T+h&&f.T+h>=o.B-h);
                punching.Add(new(f.Id,face,d,f.L-h,f.B-h,f.R+h,f.T+h,
                    2*(f.R-f.L+f.T-f.B+4*h),inside&&!overlaps&&layout.SolidPrismaticNoOpeningsReviewed,"NOT_CHECKED"));
            }
        }
        return new(cuts,punching);
    }

    // Explicit reviewed line integrations only, restricted to previously verified M30 scalar.
    public static Comparison Compare(MultiRaftHandoff.Plan p,Layout layout,Cut cut,Demand demand,
        Is456RaftSectionChecks.OneWayReference reference)
    {
        Comparison NC(string why)=>new("NOT_CHECKED",why);
        var planned=Create(p,layout).Cuts.SingleOrDefault(c=>c.Id==cut.Id);
        if(planned!=cut||!cut.GeometryEligible||p.Request.Geometry.Thickness<.3)return NC("Unsupported cut geometry or unreviewed section.");
        if(demand is null||demand.CutId!=cut.Id||demand.Units!="kN,m;kN/m"||demand.Step!="Single Value"||
            !p.Cases.Any(c=>c.SafeCase==demand.SafeCase&&c.LimitState=="ULS")||!demand.Finished||!demand.MeshConverged||
            !demand.UnaveragedAxesTransformed||demand.ModelSha256 is not {Length:64}||!demand.ModelSha256.All(Uri.IsHexDigit)||
            string.IsNullOrWhiteSpace(demand.SourceEvidence)||string.IsNullOrWhiteSpace(demand.IndependentFreeBodyEvidence)||
            demand.Segments is null||demand.Segments.Count==0||!double.IsFinite(demand.SignedFreeBodyKn))
            return NC("Missing exact concurrent ULS, result provenance, units, transformation, convergence or free body.");
        // Coordinates are distance measured along the explicit cut from its start. Integration assumes
        // linear element-side interpolation; no joint averaging, no absolute maxima, no gaps.
        double cursor=0,signed=0;
        var boundaries=p.Nodes.Select(n=>cut.Axis=="X"?n.Y-cut.Y0:n.X-cut.X0).Distinct().ToArray();
        foreach(var s in demand.Segments)
        {
            if(s is null||!double.IsFinite(s.FromM)||!double.IsFinite(s.ToM)||!double.IsFinite(s.QFromKnPerM)||!double.IsFinite(s.QToKnPerM)||
               Math.Abs(s.FromM-cursor)>1e-8||s.ToM<=s.FromM||s.ToM>cut.WidthM+1e-8||boundaries.Any(b=>b>s.FromM+1e-8&&b<s.ToM-1e-8))
                return NC("Cut line segment gaps, overlaps, unsplit mesh boundaries or invalid result values.");
            signed+=(s.ToM-s.FromM)*(s.QFromKnPerM+s.QToKnPerM)/2;cursor=s.ToM;
        }
        if(Math.Abs(cursor-cut.WidthM)>1e-8||!double.IsFinite(signed)||Math.Abs(signed-demand.SignedFreeBodyKn)>Math.Max(.01,.01*Math.Abs(demand.SignedFreeBodyKn)))
            return NC("Signed integration does not balance independent free body within 1% (0.01 kN floor).");
        var layer=layout.Layers.Single(l=>l.Axis==cut.Axis&&l.Face==cut.Face);
        double a=layer.DevelopedBars*Math.PI*layer.DiameterMm*layer.DiameterMm/4, b=cut.WidthM*1000;
        double pt=100*a/(b*cut.Dmm);
        if(reference is null||p.Request.Material.CompressiveStrengthMpa!=30||reference.ReviewedFckMpa!=30||reference.ReviewedLowerPtPercent!=.5||
            reference.ConcreteShearMpa!=.5||reference.MaximumBeamShearMpa!=3.5||!reference.ActualTensionBarsQualify||
            string.IsNullOrWhiteSpace(reference.DocumentedReference)||pt<.5||layer.DevelopedBars*layer.DiameterMm>b)
            return NC("Only reviewed M30 scalar at developed pt>=0.50% is supported.");
        // Whole-width comparison only. Signed cancellation may hide local concentrations: no local or overall PASS.
        double v=Math.Abs(signed),tau=v*1000/(b*cut.Dmm),cap=Math.Min(reference.ConcreteShearMpa,.5*reference.MaximumBeamShearMpa);
        return new(tau>cap?"FAIL_SECTION":"WITHIN_SECTION_ONLY",
            tau>cap?"Revise effective depth/section and repeat analysis; no unverified shear reinforcement sizing."
                :"Whole-width signed comparison only; local band demand, twisting, punching, anchorage and crack envelope remain NOT CHECKED.",
            v,tau,cap,tau/cap);
    }
}
