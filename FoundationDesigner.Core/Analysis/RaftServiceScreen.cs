namespace FoundationDesigner.Core.Analysis;

public static class RaftServiceScreen
{
    public enum Stage { Unspecified, Service, Ultimate }
    public enum BearingBasis { Unspecified, GrossAttested, NetUnsupported }
    public enum Status { NotChecked, WithinComputedFieldBound, ExceedsAtSample, Inconclusive }
    public sealed record Basis(string CombinationName,Stage LimitState,BearingBasis Bearing,
        double? AllowableBearingKpa,double? AllowableDownwardSettlementM);
    public sealed record Check(Status Status,string Reason,double? SampleMaximum,double? ComputedFieldUpper,double? ProvidedLimit,string Unit);
    public sealed record Checks(Check Bearing,Check Settlement);

    public static Checks Evaluate(FreeEdgeRaft.Result r,Basis b)
    {
        if(string.IsNullOrWhiteSpace(b.CombinationName)||b.LimitState!=Stage.Service)
            return new(NotChecked("Explicit named SLS combination required.","kPa"),
                NotChecked("Explicit named SLS combination required.","m"));
        var settlement=Compare(r.Samples.Max(p=>p.DownM),r.PolynomialUpperDownM,b.AllowableDownwardSettlementM,"m");
        var bearing=b.Bearing switch
        {
            BearingBasis.GrossAttested => Compare(r.Samples.Max(p=>p.PressureKpa),r.PolynomialUpperPressureKpa,b.AllowableBearingKpa,"kPa"),
            BearingBasis.NetUnsupported => NotChecked("Net pressure is not computed; an independently established net demand basis is required.","kPa"),
            _ => NotChecked("Gross bearing demand not attested; all applicable gross loads must already be included.","kPa")
        };
        return new(bearing,settlement);
    }
    private static Check NotChecked(string reason,string unit) => new(Status.NotChecked,reason,null,null,null,unit);
    private static Check Compare(double sample,double upper,double? limit,string unit)
    {
        if(limit is not double value||!double.IsFinite(value)||value<=0)
            return NotChecked("A positive finite user-supplied SLS limit is required.",unit);
        if(!double.IsFinite(sample)||!double.IsFinite(upper)||upper<=0||sample>upper*(1+1e-8))
            return NotChecked("Verified finite computed-response bounds unavailable.",unit);
        if(sample>value) return new(Status.ExceedsAtSample,"Computed response exceeds the supplied limit at a sampled point.",sample,upper,value,unit);
        if(upper<=value) return new(Status.WithinComputedFieldBound,"Numerical polynomial field bound is within the supplied limit; not a design pass or certified continuum bound.",sample,upper,value,unit);
        return new(Status.Inconclusive,"The sampled maximum is below the supplied limit but the polynomial upper bound is above it.",sample,upper,value,unit);
    }
}
