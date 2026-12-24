namespace FoundationDesigner.Core.Analysis;

/// <summary>Narrow sectional comparison for an independently accepted, centered rectangular raft scope.
/// No overall design approval, detailing, stability, geotechnical or crack-width result.</summary>
public static class Is456RaftSectionChecks
{
    public const string ConcreteBasis="IS 456:2000 + Amendments 1–6";
    public const string RaftBasis="IS 2950 (Part 1):1981 + Amendment 1";
    public enum Outcome { NotChecked, WithinSectionalComparison, ExceedsSectionalComparison }
    public enum TensionFace { Top, Bottom }
    public record DesignBasis(string ConcreteEdition,string RaftEdition,string NamedCombination,string Classification,
        bool CenteredInteriorSingleColumnSolidRectangularRaftConfirmed,bool SectionDemandAndApplicabilityReviewed);
    public record SteelLayer(double ThicknessMm,double WidthMm,double NominalFaceCoverMm,double OffsetBehindCoverMm,
        double BarDiameterMm,int DevelopedBars,double FckMpa,double FyMpa,TensionFace Face);
    public record SectionComparison(Outcome Outcome,string Reason,string Unit,double? Demand=null,double? Limit=null,
        double? EffectiveDepthMm=null,double? SteelMm2=null,double? MinimumSteelMm2=null,double? NeutralAxisMm=null);
    public record OneWayReference(double ReviewedFckMpa,double ReviewedLowerPtPercent,double ConcreteShearMpa,
        double MaximumBeamShearMpa,string DocumentedReference,bool ActualTensionBarsQualify);
    public record Column(double LengthMm,double WidthMm,double XCenterM,double YCenterM,double PunchingEffectiveDepthMm,
        bool EntireUsablePerimeterReviewed,string EffectiveDepthEvidence);
    public record TransferShare(double TotalMxKnM,double TotalMyKnM,double? ShearMxKnM,double? ShearMyKnM,
        string VerifiedCriticalCentroidApportionment);
    public record PunchComparison(Outcome Outcome,string Reason,double? NetDownKn=null,double? PerimeterMm=null,
        double? DirectMpa=null,double? TransferXMpa=null,double? TransferYMpa=null,double? PeakMpa=null,double? CapacityMpa=null);

    public static SectionComparison Flexure(DesignBasis basis,SteelLayer layer,RaftDemands.StripMoment strip)
    {
        if(!BasisOk(basis)) return NC("Named concurrent ULS, adopted code revisions and bounded applicability must be confirmed.","kN·m");
        if(!Layer(layer,out double d,out double a)||!Nonnegative(strip.PositiveKnM)||!double.IsFinite(strip.NegativeKnM)||
            strip.NegativeKnM>0||!Nonnegative(strip.AbsoluteTwistKnM))return NC("Explicit tension-bar geometry and verified signed strip actions are required.","kN·m");
        double scale=Math.Max(1,Math.Max(strip.PositiveKnM,-strip.NegativeKnM));
        if(strip.AbsoluteTwistKnM>1e-7*scale)
            return NC("A twisting demand is present; signed cancellation or automatic redistribution is not supported.","kN·m");
        double demand=layer.Face==TensionFace.Bottom?strip.PositiveKnM:-strip.NegativeKnM;
        double fyd=.87*layer.FyMpa;
        double x=fyd*a/(.36*layer.FckMpa*layer.WidthMm), xLim=(layer.FyMpa==415?.48:.46)*d;
        double min=.0012*layer.WidthMm*layer.ThicknessMm;
        if(!Positive(x)||!Positive(xLim)||!Positive(min))return NC("Flexure arithmetic unavailable.","kN·m");
        if(x>xLim) return new(Outcome.ExceedsSectionalComparison,
            "Singly reinforced ductility limit exceeded. Capacity formula for yielding tension steel was not extended beyond this limit.",
            "kN·m",demand,null,d,a,min,x);
        double moment=fyd*a*(d-.42*x)/1e6;
        if(!Positive(moment)) return NC("Flexural moment resistance unavailable.","kN·m");
        bool inside=demand<=moment&&a>=min;
        return new(inside?Outcome.WithinSectionalComparison:Outcome.ExceedsSectionalComparison,
            inside?"Singly reinforced sectional ULS moment and minimum steel check only; development, spacing and cracks are not checked.":
                "Signed face moment or minimum steel comparison exceeded; no redesign or detailing inferred.",
            "kN·m",demand,moment,d,a,min,x);
    }

    /// <summary>Soil footing wide-beam section at d from face. Reference values are supplied, never inferred from tables.</summary>
    public static SectionComparison OneWay(DesignBasis basis,SteelLayer layer,OneWayReference reference,
        double checkedDistanceFromFaceMm,RaftDemands.VerticalFreeBody freeBody,bool WholeWidthCutVerified)
    {
        if(!BasisOk(basis)||!WholeWidthCutVerified) return NC("Named concurrent ULS and an approved whole-width cut are required.","MPa");
        if(!Layer(layer,out double d,out double a)||layer.ThicknessMm<300||
            !double.IsFinite(checkedDistanceFromFaceMm)||Math.Abs(checkedDistanceFromFaceMm-d)>.001||
            !double.IsFinite(freeBody.NetDownKn)||!double.IsFinite(freeBody.AppliedDownKn)||!Nonnegative(freeBody.SoilUpKn)||
            Math.Abs(freeBody.AppliedDownKn-freeBody.SoilUpKn-freeBody.NetDownKn)>1e-8*Math.Max(1,Math.Abs(freeBody.AppliedDownKn)+freeBody.SoilUpKn))
            return NC("Need actual tension-bar depth, 300 mm or thicker prismatic slab, and a documented soil-footing cut at d.","MPa");
        double pt=100*a/(layer.WidthMm*d);
        if(reference.ReviewedFckMpa!=layer.FckMpa||!Positive(reference.ReviewedLowerPtPercent)||
            reference.ReviewedLowerPtPercent>pt||!Positive(reference.ConcreteShearMpa)||!Positive(reference.MaximumBeamShearMpa)||
            !reference.ActualTensionBarsQualify||string.IsNullOrWhiteSpace(reference.DocumentedReference)||
            reference.ReviewedFckMpa!=30||reference.ReviewedLowerPtPercent!=.5||reference.ConcreteShearMpa!=.5||reference.MaximumBeamShearMpa!=3.5)
            return NC("Only the independently reviewed M30 benchmark scalar (lower pt=0.50%, Table 19 tau=0.50 MPa, Table 20 max=3.50 MPa) is supported; verified continued tension steel is also required.","MPa");
        double stress=Math.Abs(freeBody.NetDownKn)*1000/(layer.WidthMm*d);
        double limit=Math.Min(reference.ConcreteShearMpa,.5*reference.MaximumBeamShearMpa);
        if(!Nonnegative(stress)||!Positive(limit))return NC("One-way stress or capacity unavailable.","MPa");
        return new(stress<=limit?Outcome.WithinSectionalComparison:Outcome.ExceedsSectionalComparison,
            "Prismatic solid wide-beam strip only; k=1, no enhancement near support, no shear reinforcement, and no full design or anchorage approval.",
            "MPa",stress,limit,d,a);
    }

    public static PunchComparison InteriorPunching(DesignBasis basis,FreeEdgeRaft.Result solved,Column column,
        double fck,TransferShare transfer)
    {
        if(!BasisOk(basis))return Pnc("A reviewed, named ULS basis is required.");
        if(!ColumnOk(column)||Math.Abs(column.XCenterM)>1e-9||Math.Abs(column.YCenterM)>1e-9)
            return Pnc("Only a centered rectangular support with independently established effective depth and entire solid usable perimeter is supported.");
        var input=solved.SourceInput;
        if(input is null||column.PunchingEffectiveDepthMm>=input.ThicknessM*1000)
            return Pnc("Require the actual solved raft and compatible punching effective depth.");
        double x=(column.LengthMm+column.PunchingEffectiveDepthMm)/2000,y=(column.WidthMm+column.PunchingEffectiveDepthMm)/2000;
        if(x>=input.LengthM/2||y>=input.WidthM/2)
            return Pnc("The d/2 perimeter intersects the outside edge. Edge, corner and openings remain NOT CHECKED.");
        if(!TransferOk(transfer,out _,out _))
            return Pnc("Unbalanced moment needs verified signed shear-apportioned components at the critical centroid; ETABS total moments alone are insufficient.");
        var area=RaftDemands.IntegrateInteriorControlArea(solved,new(-x,x,-y,y));
        if(area.NetDownKn<=1e-9*Math.Max(1,Math.Abs(area.AppliedDownKn)+area.SoilUpKn))
            return Pnc("The solved interior control area has no meaningful positive net downward demand.");
        return CompareInteriorArithmetic(column,fck,area.NetDownKn,transfer);
    }

    internal static PunchComparison CompareInteriorArithmetic(Column column,double fck,double netDownKn,TransferShare transfer)
    {
        if(!ColumnOk(column)||!Positive(fck)||fck is <20 or >40||!Positive(netDownKn))
            return Pnc("Only positive concurrent net-down ULS, fck 20–40 MPa, and a verified undisturbed interior perimeter are supported.");
        if(!TransferOk(transfer,out double sx,out double sy))
            return Pnc("Missing or inconsistent verified shear-apportioned moments; no pure-V fallback.");
        double d=column.PunchingEffectiveDepthMm, x=column.LengthMm+d, y=column.WidthMm+d;
        double b0=2*(x+y);
        double direct=netDownKn*1000/(b0*d);
        // Symmetric perimeter inertia and bounded corner maximum, CSI hand example PN-001.
        double ix=2*((d*y*y*y+y*d*d*d)/12+x*d*Math.Pow(y/2,2));
        double iy=2*((d*x*x*x+x*d*d*d)/12+y*d*Math.Pow(x/2,2));
        double dx=Math.Abs(sx)*1e6*(y/2)/ix,dy=Math.Abs(sy)*1e6*(x/2)/iy;
        double peak=direct+dx+dy;
        double ks=Math.Min(1,.5+Math.Min(column.LengthMm,column.WidthMm)/Math.Max(column.LengthMm,column.WidthMm));
        double capacity=ks*.25*Math.Sqrt(fck);
        if(!Positive(ix)||!Positive(iy)||!Positive(peak)||!Positive(capacity))return Pnc("Punching arithmetic unavailable.");
        return new(peak<=capacity?Outcome.WithinSectionalComparison:Outcome.ExceedsSectionalComparison,
            "Concrete-only comparison at the full rectangular interior perimeter. No link/stud, local flexural transfer, openings, or design qualification.",
            netDownKn,b0,direct,dx,dy,peak,capacity);
    }
    private static bool TransferOk(TransferShare t,out double sx,out double sy)
    {
        sx=t.ShearMxKnM??0;sy=t.ShearMyKnM??0;
        if(!double.IsFinite(t.TotalMxKnM)||!double.IsFinite(t.TotalMyKnM)||!double.IsFinite(sx)||!double.IsFinite(sy))return false;
        const double tiny=1e-9; // numerical roundoff only; engineering moment is never discarded by a practical limit
        if(Math.Abs(t.TotalMxKnM)<=tiny&&Math.Abs(t.TotalMyKnM)<=tiny)
            return Math.Abs(sx)<=tiny&&Math.Abs(sy)<=tiny;
        if(string.IsNullOrWhiteSpace(t.VerifiedCriticalCentroidApportionment)||t.ShearMxKnM is null||t.ShearMyKnM is null)
            return false;
        return Plausible(t.TotalMxKnM,sx)&&Plausible(t.TotalMyKnM,sy);
        static bool Plausible(double total,double shear)=>Math.Abs(total)<=1e-9?Math.Abs(shear)<=1e-9:
            Math.Sign(total)==Math.Sign(shear)&&Math.Abs(shear)>0&&Math.Abs(shear)<Math.Abs(total);
    }
    private static bool ColumnOk(Column c)=>Positive(c.LengthMm)&&Positive(c.WidthMm)&&Positive(c.PunchingEffectiveDepthMm)&&
        double.IsFinite(c.XCenterM)&&double.IsFinite(c.YCenterM)&&c.EntireUsablePerimeterReviewed&&!string.IsNullOrWhiteSpace(c.EffectiveDepthEvidence);
    private static bool Layer(SteelLayer r,out double d,out double a)
    {
        d=r.ThicknessMm-r.NominalFaceCoverMm-r.OffsetBehindCoverMm-r.BarDiameterMm/2;
        a=r.DevelopedBars*Math.PI*r.BarDiameterMm*r.BarDiameterMm/4;
        return Positive(d)&&Positive(a)&&Positive(r.WidthMm)&&r.NominalFaceCoverMm>=Math.Max(50,r.BarDiameterMm)&&Nonnegative(r.OffsetBehindCoverMm)&&
            Positive(r.BarDiameterMm)&&r.DevelopedBars>0&&r.FckMpa is >=20 and <=40&&r.FyMpa is (415 or 500)&&
            r.DevelopedBars*r.BarDiameterMm<=r.WidthMm&&r.BarDiameterMm<=r.ThicknessMm/8&&Enum.IsDefined(r.Face);
    }
    private static bool BasisOk(DesignBasis b)=>b.ConcreteEdition==ConcreteBasis&&b.RaftEdition==RaftBasis&&b.Classification=="ULS"&&
        !string.IsNullOrWhiteSpace(b.NamedCombination)&&b.CenteredInteriorSingleColumnSolidRectangularRaftConfirmed&&b.SectionDemandAndApplicabilityReviewed;
    private static bool Positive(double d)=>double.IsFinite(d)&&d>0;
    private static bool Nonnegative(double d)=>double.IsFinite(d)&&d>=0;
    private static SectionComparison NC(string why,string unit)=>new(Outcome.NotChecked,why,unit);
    private static PunchComparison Pnc(string why)=>new(Outcome.NotChecked,why);
}
