using FoundationDesigner.Core.Models;

namespace FoundationDesigner.Core.Analysis;

/// <summary>Signed rigid-footing SLS sizing. No structural or geotechnical adoption approval.</summary>
public static class ConstrainedFootingSize
{
    public enum BearingBasis { Gross, NetGrossMinusExplicitUniformReference }
    public enum SearchStatus { Accepted, NoFeasibleCandidate, ContactCoverageIncomplete }
    public enum ContactStatus { FullCompression, SeparationOrZeroPressure, NoCompressiveEquilibrium, UnsupportedBiaxialSeparation }
    public sealed record AxisGrid(double MinM,double MaxM,double StepM);
    public sealed record Geometry(AxisGrid LengthX,AxisGrid WidthY,double ThicknessM,double ColumnX,double ColumnY,
        double JointOffsetX,double JointOffsetY,double JointHeightAboveBaseM);
    public sealed record Criteria(BearingBasis Basis,double AllowableKpa,double AdditionalGrossPressureKpa,
        double? ExplicitNetReferenceKpa,bool NetDefinitionAttested,bool RequireNoUplift,double NoUpliftToleranceKpa,
        double? SpringKnPerM3,double? SettleLimitM);
    public sealed record Action(string Name,LoadCombinationType Stage,double Fx,double Fy,double DownwardP,double Mx,double My,double Mz);
    public sealed record Transferred(Action Source,double MxAtBase,double MyAtBase,double MzAtBase);
    public sealed record ServiceCheck(string Combination,ContactStatus Contact,double? MinimumGrossPressureKpa,
        double? PeakGrossPressureKpa,double? DemandAtSpecifiedBasisKpa,double? DownwardSettlementM,double? ContactAreaM2,
        bool Accepted,string Reason);
    public sealed record Candidate(double LengthX,double WidthY,IReadOnlyList<ServiceCheck> Checks,string GoverningBearingCombo);
    public sealed record SearchResult(SearchStatus Status,Candidate? Selection,int Evaluated,int UnknownContact,
        int RejectedNoUplift,int RejectedPressureOrSettlement,IReadOnlyList<Transferred> SignedActions);

    public static SearchResult Select(Geometry g, Criteria c, IReadOnlyList<Action> actions)
    {
        if(!Pos(g.ThicknessM)||!Pos(g.ColumnX)||!Pos(g.ColumnY)||!Finite(g.JointOffsetX,g.JointOffsetY,g.JointHeightAboveBaseM)||
            g.JointHeightAboveBaseM<0||!Enum.IsDefined(c.Basis)||!Pos(c.AllowableKpa)||
            !Finite(c.AdditionalGrossPressureKpa,c.NoUpliftToleranceKpa)||c.AdditionalGrossPressureKpa<0||c.NoUpliftToleranceKpa<0||
            (c.SpringKnPerM3 is { } k&&!Pos(k))||(c.SettleLimitM is { } s&&(!Pos(s)||c.SpringKnPerM3 is null))||
            (c.Basis==BearingBasis.NetGrossMinusExplicitUniformReference&&
                (!c.NetDefinitionAttested||c.ExplicitNetReferenceKpa is not { } r||!double.IsFinite(r)||r<0)))
            throw new ArgumentException("Require explicit valid geometry, pressure basis, and user-supplied criteria; settlement limit also requires positive spring stiffness.");
        if(actions.Count is <1 or >30 || actions.Any(a=>a is null||string.IsNullOrWhiteSpace(a.Name)||
            a.Stage is not (LoadCombinationType.Service or LoadCombinationType.Ultimate)||!Finite(a.Fx,a.Fy,a.DownwardP,a.Mx,a.My,a.Mz))||
            actions.Select(a=>a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=actions.Count||
            !actions.Any(a=>a.Stage==LoadCombinationType.Service))
            throw new ArgumentException("Require distinct explicitly typed finite combinations, including at least one SLS combination.");
        var actionsAtBase=Array.AsReadOnly(actions.Select(a=>Transfer(g,a)).ToArray());
        var cases=actionsAtBase.Where(a=>a.Source.Stage==LoadCombinationType.Service).ToArray();
        var x=Grid(g.LengthX);var y=Grid(g.WidthY);
        if((long)x.Length*y.Length>20000) throw new ArgumentException("Footing dimension grid exceeds 20,000 combinations.");
        var candidates=(from l in x from b in y
            where l/2>=Math.Abs(g.JointOffsetX)+g.ColumnX/2 && b/2>=Math.Abs(g.JointOffsetY)+g.ColumnY/2
            orderby l*b,Math.Max(l/b,b/l),l,b select (l,b)).ToArray();
        int evaluated=0,unresolved=0,contactRejected=0,demandRejected=0;
        foreach(var (l,b) in candidates)
        {
            evaluated++;
            var checks=cases.Select(a=>Check(l,b,c,a)).ToArray();
            if(checks.All(v=>v.Accepted))
            {
                var governing=checks.MaxBy(v=>v.DemandAtSpecifiedBasisKpa)!.Combination;
                return new(SearchStatus.Accepted,new(l,b,Array.AsReadOnly(checks),governing),evaluated,
                    unresolved,contactRejected,demandRejected,actionsAtBase);
            }
            if(checks.Any(v=>!v.Accepted&&v.Contact==ContactStatus.UnsupportedBiaxialSeparation&&!c.RequireNoUplift)) unresolved++;
            else if(checks.Any(v=>!v.Accepted&&(v.Contact!=ContactStatus.FullCompression ||
                c.RequireNoUplift&&v.MinimumGrossPressureKpa<=c.NoUpliftToleranceKpa))) contactRejected++;
            else demandRejected++;
        }
        return new(unresolved>0?SearchStatus.ContactCoverageIncomplete:SearchStatus.NoFeasibleCandidate,null,evaluated,
            unresolved,contactRejected,demandRejected,actionsAtBase);
    }

    // r=(joint x offset, joint y offset, height), F=(Fx,Fy,-P), right-handed global z upward.
    public static Transferred Transfer(Geometry g,Action a)
    {
        double mx=a.Mx-g.JointOffsetY*a.DownwardP-g.JointHeightAboveBaseM*a.Fy;
        double my=a.My+g.JointHeightAboveBaseM*a.Fx+g.JointOffsetX*a.DownwardP;
        double mz=a.Mz+g.JointOffsetX*a.Fy-g.JointOffsetY*a.Fx;
        if(!Finite(mx,my,mz)) throw new ArgumentException("Transferring signed actions exceeded numeric bounds.");
        return new(a,mx,my,mz);
    }

    private static ServiceCheck Check(double l,double b,Criteria c,Transferred a)
    {
        double area=l*b;
        double total=a.Source.DownwardP+c.AdditionalGrossPressureKpa*area;
        double soilMx=-a.MxAtBase, soilMy=-a.MyAtBase;
        double q0=total/area,excursion=6*Math.Abs(soilMx)/(area*b)+6*Math.Abs(soilMy)/(area*l);
        double qmin=q0-excursion,qmax=q0+excursion, contactArea=area;
        string name=a.Source.Name;
        if(!Pos(total)||!Finite(q0,qmin,qmax)) return Reject(ContactStatus.NoCompressiveEquilibrium,"No finite positive gross compression.");
        ContactStatus contact=ContactStatus.FullCompression;
        double tolerance=1e-10*Math.Max(qmax,1);
        if(qmin<=tolerance)
        {
            contact=ContactStatus.SeparationOrZeroPressure;
            if(c.RequireNoUplift) return Reject(contact,"No-uplift SLS criterion rejected the affine trial; no tensile soil pressure accepted.");
            if(soilMx!=0&&soilMy!=0)
                return Reject(ContactStatus.UnsupportedBiaxialSeparation,"Biaxial separation requires an independently qualified nonlinear contact solve.");
            double span=soilMx==0?l:b;
            double across=soilMx==0?b:l;
            double e=Math.Abs(soilMx==0?soilMy:soilMx)/total;
            if(!double.IsFinite(e)||e>=span/2)
                return Reject(ContactStatus.NoCompressiveEquilibrium,"Resultant is outside the stable compression footprint.");
            double contactLength=Math.Min(span,3*(span/2-e));
            contactArea=contactLength*across;
            qmin=0;
            qmax=2*total/contactArea;
            double reconstructed=span/2-contactLength/3;
            if(!Pos(contactArea)||!Pos(qmax)||Math.Abs(reconstructed-e)>1e-8*span)
                return Reject(ContactStatus.NoCompressiveEquilibrium,"Uniaxial contact reconstruction failed.");
        }
        if(c.RequireNoUplift&&qmin<=Math.Max(tolerance,c.NoUpliftToleranceKpa))
            return new(name,contact,qmin,qmax,null,null,contactArea,false,"Minimum gross pressure did not exceed the stated no-uplift margin.");
        double demand=c.Basis==BearingBasis.Gross?qmax:qmax-c.ExplicitNetReferenceKpa!.Value;
        double? settlement=c.SpringKnPerM3 is { } spring?qmax/spring:null;
        if(!double.IsFinite(demand)||settlement is { } sm&&!double.IsFinite(sm))
            return Reject(ContactStatus.NoCompressiveEquilibrium,"Computed demand or modeled settlement nonfinite.");
        bool pass=demand<=c.AllowableKpa&&(c.SettleLimitM is null||settlement!.Value<=c.SettleLimitM.Value);
        return new(name,contact,qmin,qmax,demand,settlement,contactArea,pass,
            pass?"Bounded SLS pressure/contact screen accepted; structural design not checked.":"Bearing or supplied model settlement limit exceeded.");

        ServiceCheck Reject(ContactStatus s,string reason)=>new(name,s,null,null,null,null,null,false,reason);
    }

    private static double[] Grid(AxisGrid axis)
    {
        if(!Pos(axis.MinM)||!Pos(axis.MaxM)||!Pos(axis.StepM)||axis.MaxM<axis.MinM)
            throw new ArgumentException("Each dimension requires positive ordered limits and explicit increments.");
        double count=(axis.MaxM-axis.MinM)/axis.StepM;
        if(!double.IsFinite(count)||count>10000) throw new ArgumentException("Dimension grid exceeds its explicit search limit.");
        return Enumerable.Range(0,1+(int)Math.Floor(count+1e-10)).Select(i=>axis.MinM+i*axis.StepM).
            Where(v=>v<=axis.MaxM+1e-10*Math.Max(1,axis.MaxM)).ToArray();
    }
    private static bool Pos(double d)=>double.IsFinite(d)&&d>0;
    private static bool Finite(params double[] a)=>a.All(double.IsFinite);
}
