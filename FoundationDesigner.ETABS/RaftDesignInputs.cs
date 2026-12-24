namespace FoundationDesigner.ETABS;

/// <summary>Explicit grade labels for the previously bounded independent IS456 review only.
/// A grade selection is not a material certificate or code/ductility compliance declaration.</summary>
public static class RaftDesignInputs
{
    public sealed record Grades(string ConcreteGrade,string ReinforcementGrade,double FyMpa,double FuMpa,
        double ElasticSteelMpa,double ThermalSteelPerC,string ReviewedMaterialEvidence);
    public const double NominalBandWidthM=1;
    public record Band(string Name,string Layer,double Lower,double Upper,double Center,double HalfWidth);
    public static IReadOnlyList<string> ConcreteGrades {get;}=Array.AsReadOnly(new[]{"M20","M25","M30","M35","M40"});
    public static IReadOnlyList<string> ReinforcementGrades {get;}=Array.AsReadOnly(new[]{"Fe415","Fe500"});
    public static double Fck(string grade)=>grade switch {"M20"=>20,"M25"=>25,"M30"=>30,"M35"=>35,"M40"=>40,_=>throw new ArgumentException("Unreviewed concrete grade.")};
    public static double Fy(string grade)=>grade switch {"Fe415"=>415,"Fe500"=>500,_=>throw new ArgumentException("Unreviewed rebar grade.")};
    public static void Verify(Grades grades,SafeFoundationHandoff.Material concrete)
    {
        ArgumentNullException.ThrowIfNull(grades);
        if(Fck(grades.ConcreteGrade)!=concrete.CompressiveStrengthMpa||Fy(grades.ReinforcementGrade)!=grades.FyMpa||
            !double.IsFinite(grades.FuMpa)||grades.FuMpa<grades.FyMpa||
            !double.IsFinite(grades.ElasticSteelMpa)||grades.ElasticSteelMpa<=0||!double.IsFinite(grades.ThermalSteelPerC)||
            string.IsNullOrWhiteSpace(grades.ReviewedMaterialEvidence))
            throw new ArgumentException("Specify explicit selected grade matching fck/fy in MPa, reviewed fu/Es/thermal and material evidence.");
    }
    /// <summary>Contiguous 1 m nominal strips from lower edge, last remainder clipped; no automatic widening.</summary>
    public static IReadOnlyList<Band> Bands(string layer,double lower,double upper,double nominalWidth=NominalBandWidthM)
    {
        if(layer is not("A" or "B")||!double.IsFinite(lower)||!double.IsFinite(upper)||upper<=lower||
            upper-lower>128||!double.IsFinite(nominalWidth)||nominalWidth<=0||(upper-lower)/nominalWidth>128)throw new ArgumentException("Invalid strip span or excessive band count.");
        var bands=new List<Band>();
        double lo=lower;
        for(int i=0;lo<upper-1e-8;i++){
            double hi=Math.Min(upper,lower+(i+1)*nominalWidth);
            if(hi-lo<=1e-8)throw new ArgumentException("Numerically degenerate edge strip.");
            bands.Add(new($"MR_STRIP_{layer}_{i+1:000}",layer,lo,hi,(lo+hi)/2,(hi-lo)/2));
            lo=hi;
        }
        if(bands.Count==0||Math.Abs(bands.Sum(b=>b.Upper-b.Lower)-(upper-lower))>1e-8)
            throw new ArgumentException("Strip band coverage incomplete.");
        return bands.AsReadOnly();
    }
}
