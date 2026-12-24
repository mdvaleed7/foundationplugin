using C=FoundationDesigner.Core.Analysis.Is456RaftSectionChecks;

namespace FoundationDesigner.Core.Analysis;

/// <summary>Offline reviewed-data workflow. It does not acquire, infer or validate native SAFE design inputs.</summary>
public static class ReviewedRaftDesign
{
    public record Roster(string Name,string LimitState);
    public record Mat(string Direction,C.SteelLayer Steel,double CenterSpacingMm,double LeftBarCenterMm,double MaxAggregateMm);
    public record Cut(string Direction,string Side,C.TensionFace TensionFace,double DistanceFromFaceMm,
        C.OneWayReference Reference,RaftDemands.VerticalFreeBody Demand,bool WholeWidthAndOriginVerified);
    public record Punch(RaftDemands.VerticalFreeBody Demand,C.TransferShare Transfer,bool SamePerimeterAndLoadsVerified);
    public record Crack(string Direction,C.TensionFace Face,double ServiceSteelStressMpa,double NeutralAxisMm,
        double ReviewedMeanSurfaceStrain,double ReviewedApplicableLimitMm,string StressAndLimitEvidence);
    public record Case(string Name,string LimitState,string DemandSource,string SourceSha256,bool ConcurrentAndReviewed,
        RaftDemands.StripMoment? X,RaftDemands.StripMoment? Y,IReadOnlyList<Cut>? Cuts,Punch? Punching,IReadOnlyList<Crack>? Cracks);
    public record Request(string ConcreteEdition,string RaftEdition,bool AdoptedForProject,bool SupportedCenteredSingleInteriorNoOpening,
        double RaftXMM,double RaftYMM,double ThicknessMm,C.Column Column,double FckMpa,
        IReadOnlyList<Roster> Expected,IReadOnlyList<Mat> Reinforcement,IReadOnlyList<Case> Cases);
    public record Row(string Check,string Key,string? GoverningCase,string Status,double? Demand,double? Limit,string Unit,string Reason);
    public record Report(string OverallDesign,string Basis,IReadOnlyList<Roster> SelectedCases,IReadOnlyList<Case> Evidence,
        IReadOnlyList<Row> Results,IReadOnlyList<Row> IndividualCaseChecks,IReadOnlyList<string> Exclusions);

    private static readonly (string Dir,C.TensionFace Face)[] Keys =
        [("X",C.TensionFace.Top),("X",C.TensionFace.Bottom),("Y",C.TensionFace.Top),("Y",C.TensionFace.Bottom)];

    public static Report Run(Request r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if(r.Expected is null||r.Cases is null||r.Reinforcement is null||r.Column is null||
            r.Expected.Any(x=>x is null)||r.Cases.Any(x=>x is null)||
            r.Reinforcement.Any(x=>x is null||x.Steel is null)||r.Cases.Any(x=>
                x.Cuts?.Any(y=>y is null||y.Reference is null||y.Demand is null)==true||
                x.Cracks?.Any(y=>y is null)==true||(x.Punching is { } p&&(p.Demand is null||p.Transfer is null))))
            throw new ArgumentException("Design review has missing record data.");
        var rows=new List<Row>();
        var detail=new List<Row>();
        var exclusions=new[]{"No SAFE-native code design result inferred.","Stability, geotechnical capacity and settlement, crack envelope outside the verified points, anchorage, laps, durability/fire cover and full detailing NOT CHECKED.",
            "No openings, offset columns, edges/corners, multiple columns, transfer apportionment, unsupported torsion or shear reinforcement."};
        Report Result()=>new("NOT_CHECKED",$"{r.ConcreteEdition}; {r.RaftEdition}",r.Expected,r.Cases,rows.AsReadOnly(),detail.AsReadOnly(),exclusions);
        if(r.ConcreteEdition!=C.ConcreteBasis||r.RaftEdition!=C.RaftBasis||!r.AdoptedForProject||
            !r.SupportedCenteredSingleInteriorNoOpening||!Pos(r.RaftXMM)||!Pos(r.RaftYMM)||!Pos(r.ThicknessMm)||!Pos(r.FckMpa)||
            r.Column.XCenterM!=0||r.Column.YCenterM!=0)
        {
            rows.Add(Nc("Applicability","All","Exact adopted editions, centered interior, single column and solid rectangular geometry must be reviewed."));
            return Result();
        }
        if(r.Expected.Count is <1 or >30||!r.Expected.Any(x=>x.LimitState=="ULS")||
            r.Expected.Any(x=>string.IsNullOrWhiteSpace(x.Name)||x.LimitState is not ("ULS" or "SLS"))||
            r.Expected.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=r.Expected.Count||
            r.Cases.Count!=r.Expected.Count||r.Cases.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=r.Cases.Count||
            r.Expected.Any(x=>!r.Cases.Any(y=>y.Name==x.Name&&y.LimitState==x.LimitState))||
            r.Cases.Any(x=>!x.ConcurrentAndReviewed||x.DemandSource!="INDEPENDENT_REVIEWED_CONCURRENT_DEMAND"||
                x.SourceSha256 is not {Length:64}||x.SourceSha256.Any(c=>!Uri.IsHexDigit(c))))
        {
            rows.Add(Nc("Case coverage","All","Every explicitly selected case needs an exact unique corresponding reviewed concurrent demand, matching SLS or ULS; native plot samples and mixed envelopes are not accepted."));
            return Result();
        }
        if(r.Reinforcement.Count!=4||Keys.Any(k=>r.Reinforcement.Count(a=>a.Direction==k.Dir&&a.Steel.Face==k.Face)!=1))
        {
            rows.Add(Nc("Reinforcement","All","Supply one actual reviewed layout for each direction and face."));
            return Result();
        }
        var mats=r.Reinforcement.ToDictionary(a=>(a.Direction,a.Steel.Face));
        var valid=new HashSet<(string,C.TensionFace)>();
        foreach(var k in Keys)
        {
            var m=mats[k];
            var layout=Layout(m,r,k.Dir);
            rows.Add(layout);
            if(layout.Status=="WithinSectionalComparison")valid.Add(k);
        }
        foreach(var face in new[]{C.TensionFace.Top,C.TensionFace.Bottom})
        {
            var x=mats[("X",face)].Steel;var y=mats[("Y",face)].Steel;
            double centerSeparation=Math.Abs(Depth(x)-Depth(y));
            if(!double.IsFinite(centerSeparation)||centerSeparation+1e-8<(x.BarDiameterMm+y.BarDiameterMm)/2)
            {
                valid.Remove(("X",face)); valid.Remove(("Y",face));
                rows.Add(Nc("Orthogonal layers",face.ToString(),"Explicit crossed bar centrelines overlap; no strength or crack check based on this layout."));
            }
        }
        var ultimate=r.Cases.Where(x=>x.LimitState=="ULS").ToArray();
        var service=r.Cases.Where(x=>x.LimitState=="SLS").ToArray();
        C.DesignBasis Basis(Case c)=>new(r.ConcreteEdition,r.RaftEdition,c.Name,c.LimitState,true,true);
        foreach(var k in Keys)
        {
            string key=$"{k.Dir}-{k.Face}";
            if(!valid.Contains(k)) {rows.Add(Nc("Flexure",key,"Actual reinforcement schedule is unsupported or does not satisfy the bounded checks."));continue;}
            var checks=ultimate.Select(c=>
            {
                var d=k.Dir=="X"?c.X:c.Y;
                return d is null||!Near(d.SignedKnM,d.PositiveKnM+d.NegativeKnM)||!double.IsFinite(d.SignedTwistKnM)||
                    d.AbsoluteTwistKnM+1e-9<Math.Abs(d.SignedTwistKnM)?Nc("Flexure",key,"Signed demand absent or not consistent for "+c.Name):From("Flexure",key,c.Name,C.Flexure(Basis(c),mats[k].Steel,d));
            }).ToArray();
            detail.AddRange(checks);
            rows.Add(Envelope("Flexure",key,checks));
        }

        foreach(string dir in new[]{"X","Y"})foreach(string side in new[]{"Negative","Positive"})
        {
            string key=$"{dir}-{side}";
            var checks=ultimate.Select(c=>
            {
                var matches=c.Cuts?.Where(x=>x.Direction==dir&&x.Side==side).ToArray();
                if(matches is not {Length:1}||!valid.Contains((dir,matches[0].TensionFace)))
                    return Nc("One-way shear",key,"Exact cut/tension layout absent for "+c.Name);
                var a=matches[0];var section=mats[(dir,a.TensionFace)].Steel;
                double expectedWidth=dir=="X"?r.RaftYMM:r.RaftXMM;
                return From("One-way shear",key,c.Name,C.OneWay(Basis(c),section,a.Reference,a.DistanceFromFaceMm,a.Demand,
                    a.WholeWidthAndOriginVerified&&Near(section.WidthMm,expectedWidth)));
            }).ToArray();
            detail.AddRange(checks);
            rows.Add(Envelope("One-way shear",key,checks));
        }

        var pc=ultimate.Select(c=>
        {
            var p=c.Punching; var d=r.Column.PunchingEffectiveDepthMm;
            double dx=Depth(mats[("X",C.TensionFace.Bottom)].Steel),dy=Depth(mats[("Y",C.TensionFace.Bottom)].Steel);
            if(p is null||!p.SamePerimeterAndLoadsVerified||!r.Column.EntireUsablePerimeterReviewed||
                !valid.Contains(("X",C.TensionFace.Bottom))||!valid.Contains(("Y",C.TensionFace.Bottom))||d<Math.Min(dx,dy)-.001||d>Math.Max(dx,dy)+.001||
                !(d>0&&d<r.ThicknessMm&&r.Column.LengthMm+d<r.RaftXMM&&r.Column.WidthMm+d<r.RaftYMM)||
                !double.IsFinite(p.Demand.AppliedDownKn)||!double.IsFinite(p.Demand.SoilUpKn)||p.Demand.SoilUpKn<0||
                !Near(p.Demand.AppliedDownKn-p.Demand.SoilUpKn,p.Demand.NetDownKn))
                return Nc("Punching","Interior","Verified concurrent perimeter force, geometry or transfer absent for "+c.Name);
            var v=C.CompareInteriorArithmetic(r.Column,r.FckMpa,p.Demand.NetDownKn,p.Transfer);
            return new Row("Punching","Interior",c.Name,v.Outcome.ToString(),v.PeakMpa,v.CapacityMpa,"MPa",v.Reason);
        }).ToArray();
        detail.AddRange(pc);
        rows.Add(Envelope("Punching","Interior",pc));

        foreach(var k in Keys)
        {
            string key=$"{k.Dir}-{k.Face}";
            if(service.Length==0||!valid.Contains(k)){rows.Add(Nc("Annex F crack",key,"A reviewed SLS case and physical reinforcement layout are required."));continue;}
            var checks=service.Select(c=>
            {
                var matches=c.Cracks?.Where(x=>x.Direction==k.Dir&&x.Face==k.Face).ToArray();
                return matches is {Length:1}?CrackAtMidPitch(c.Name,mats[k],matches[0]):
                    Nc("Annex F crack",key,"SLS stress, neutral axis and verified service strain absent for "+c.Name);
            }).ToArray();
            detail.AddRange(checks);
            rows.Add(Envelope("Annex F crack",key,checks));
        }
        return Result();
    }

    private static Row Layout(Mat m,Request r,string dir)
    {
        var a=m.Steel;double d=Depth(a),w=dir=="X"?r.RaftYMM:r.RaftXMM;
        string key=$"{dir}-{a.Face}";
        if(!Near(a.ThicknessMm,r.ThicknessMm)||!Near(a.WidthMm,w)||!Near(a.FckMpa,r.FckMpa)||!Pos(d)||
            !Pos(m.CenterSpacingMm)||!Pos(m.LeftBarCenterMm)||!Pos(m.MaxAggregateMm)||!Pos(a.BarDiameterMm)||
            !double.IsFinite(a.NominalFaceCoverMm)||!double.IsFinite(a.OffsetBehindCoverMm)||a.OffsetBehindCoverMm<0||
            a.NominalFaceCoverMm<Math.Max(50,a.BarDiameterMm)||a.FyMpa is not(415 or 500)||a.FckMpa is <20 or >40||a.DevelopedBars<2)
            return Nc("Layout",key,"Explicit full-width strip, positive geometry and reviewed cover/material/layers required.");
        double last=m.LeftBarCenterMm+(a.DevelopedBars-1)*m.CenterSpacingMm;
        double sideBound=Math.Max(50,a.BarDiameterMm)+a.BarDiameterMm/2;
        if(m.LeftBarCenterMm<sideBound||a.WidthMm-last<sideBound||
            m.LeftBarCenterMm>m.CenterSpacingMm||a.WidthMm-last>m.CenterSpacingMm)
            return Nc("Layout",key,"Developed bars and actual edge locations do not fit this bounded full-width layout.");
        double area=a.DevelopedBars*Math.PI*Math.Pow(a.BarDiameterMm,2)/4;
        double asMin=.0012*a.WidthMm*a.ThicknessMm;
        double asMax=.36*a.FckMpa*a.WidthMm*(a.FyMpa==415?.48:.46)*d/(.87*a.FyMpa);
        double pitchMax=Math.Min(3*d,300),clearMin=Math.Max(a.BarDiameterMm,m.MaxAggregateMm+5);
        bool ok=a.BarDiameterMm<=a.ThicknessMm/8&&area>=asMin&&area<=asMax&&
            m.CenterSpacingMm<=pitchMax&&m.CenterSpacingMm-a.BarDiameterMm>=clearMin;
        return new("Layout",key,null,ok?"WithinSectionalComparison":"ExceedsSectionalComparison",area,asMax,"mm²",
            FormattableString.Invariant($"As,min={asMin:G6} mm², ductility-derived As,max={asMax:G6} mm²; d={d:G6} mm; bar diameter={a.BarDiameterMm:G6} mm; actual pitch={m.CenterSpacingMm:G6} mm vs {pitchMax:G6} mm max; clear gap vs {clearMin:G6} mm min. No anchorage/fire/exposure detailing check."));
    }

    private static Row CrackAtMidPitch(string name,Mat m,Crack c)
    {
        var a=m.Steel;double d=Depth(a),x=c.NeutralAxisMm,h=a.ThicknessMm;
        string key=$"{m.Direction}-{a.Face}";
        if(!Pos(c.ServiceSteelStressMpa)||c.ServiceSteelStressMpa>.8*a.FyMpa||!Pos(x)||x>=d||
            !Pos(c.ReviewedMeanSurfaceStrain)||!Pos(c.ReviewedApplicableLimitMm)||c.ReviewedApplicableLimitMm>.1||
            string.IsNullOrWhiteSpace(c.StressAndLimitEvidence))
            return Nc("Annex F crack",key,"Verified SLS cracked-section data and conservative explicit limit ≤0.10 mm required for "+name+".");
        double surfaceElastic=c.ServiceSteelStressMpa/200000*(h-x)/(d-x);
        if(!Pos(surfaceElastic)||c.ReviewedMeanSurfaceStrain>surfaceElastic*(1+1e-8))
            return Nc("Annex F crack",key,"Reviewed mean strain inconsistent with supplied elastic service stress/axis for "+name+".");
        double cover=a.NominalFaceCoverMm+a.OffsetBehindCoverMm,rad=a.BarDiameterMm/2;
        double acr=Math.Sqrt(Math.Pow(cover+rad,2)+Math.Pow(m.CenterSpacingMm/2,2))-rad;
        double crack=3*acr*c.ReviewedMeanSurfaceStrain/(1+2*(acr-cover)/(h-x));
        if(!Pos(crack))return Nc("Annex F crack",key,"Crack calculation out of scope.");
        return new("Annex F crack",key,name,crack<=c.ReviewedApplicableLimitMm?"WithinSectionalComparison":"ExceedsSectionalComparison",
            crack,c.ReviewedApplicableLimitMm,"mm","Annex F at an interior uniform-pitch midpoint; reviewed service mean strain and project limit. Not a crack envelope for the whole raft; no restrained shrinkage or edge crack check.");
    }

    private static Row Envelope(string check,string key,Row[] rows)
    {
        if(rows.Length==0||rows.Any(x=>x.Status=="NotChecked"))
            return Nc(check,key,"Envelope incomplete: "+string.Join(" ",rows.Where(x=>x.Status=="NotChecked").Select(x=>x.Reason)));
        var explicitFailure=rows.FirstOrDefault(x=>x.Status=="ExceedsSectionalComparison"&&(!x.Demand.HasValue||!x.Limit.HasValue||x.Demand<=x.Limit));
        if(explicitFailure is not null)return explicitFailure;
        return rows.MaxBy(x=>x.Demand!.Value/x.Limit!.Value)!;
    }
    private static Row From(string check,string key,string name,C.SectionComparison c)=>
        new(check,key,name,c.Outcome.ToString(),c.Demand,c.Limit,c.Unit,c.Reason);
    private static Row Nc(string c,string k,string s)=>new(c,k,null,"NotChecked",null,null,"",s);
    private static double Depth(C.SteelLayer a)=>a.ThicknessMm-a.NominalFaceCoverMm-a.OffsetBehindCoverMm-a.BarDiameterMm/2;
    private static bool Near(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=1e-8*Math.Max(1,Math.Abs(b));
    private static bool Pos(double a)=>double.IsFinite(a)&&a>0;
}
