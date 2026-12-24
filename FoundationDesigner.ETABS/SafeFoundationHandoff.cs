using FoundationDesigner.Core.Analysis;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.ETABS;

public sealed record EtabsJointLocation(string JointId,double GlobalXM,double GlobalYM,double GlobalZM);
public sealed record BoundFootingSource(EtabsCombinationCatalog Catalog, EtabsJointLocation Joint, EtabsReactionImport Import);

public static class SafeFoundationHandoff
{
    public sealed record Material(string Name,double ElasticModulusKpa,double PoissonRatio,double ThermalCoefficientPerC,
        double CompressiveStrengthMpa);
    public sealed record AnalysisPolicy(bool AllowInPlaneNumericalGauges,string SelfWeightTreatment);
    public sealed record Source(string EtabsVersion,string ModelSha256,string JointId,double JointGlobalXM,
        double JointGlobalYM,double JointGlobalZM,DateTimeOffset ReadUtc);
    public sealed record Geometry(double LengthXM,double WidthYM,double ThicknessM,double CenterGlobalXM,double CenterGlobalYM,
        double BaseGlobalZM,double ColumnLengthXM,double ColumnWidthYM);
    public sealed record Soil(double StiffnessKnPerM3,bool CompressionOnly,bool NoUpliftRequiredAtSls);
    public sealed record Vector(double Fx,double Fy,double Fz);
    public sealed record Moment(double Mx,double My,double Mz);
    public sealed record Case(string Name,string LimitState,double Factor,bool AlreadyCombined,Vector ForceGlobalKn,
        Moment MomentAtSourceJointKnM,Moment MomentAtBaseCenterKnM,double UniformAdditionalDownwardPressureKpa);
    public sealed record Manifest(int SchemaVersion,string Units,string Axis,Source Source,Geometry Geometry,Soil Soil,Material Material,
        AnalysisPolicy Analysis,IReadOnlyList<Case> IndependentCases,string SizingStatus,string StructuralDesignStatus);

    public static Manifest Create(BoundFootingSource source,ConstrainedFootingSize.Geometry input,ConstrainedFootingSize.Criteria criteria,
        Material material, AnalysisPolicy analysis,double? explicitlySuppliedUlsUniformKpa)
    {
        if(criteria.SpringKnPerM3 is not double ks||!Positive(ks)||
            string.IsNullOrWhiteSpace(material.Name)||!Positive(material.ElasticModulusKpa)||!Positive(material.CompressiveStrengthMpa)||
            !double.IsFinite(material.PoissonRatio)||material.PoissonRatio<0||material.PoissonRatio>=.5||
            !double.IsFinite(material.ThermalCoefficientPerC)||
            analysis.SelfWeightTreatment is not ("IncludedInSuppliedActions" or "ExcludedExplicitly"))
            throw new ArgumentException("SAFE handoff requires supplied material properties, calibrated spring stiffness and explicit self-weight treatment.");
        if(source.Catalog.Model!=source.Import.Model || !source.Catalog.Model.Locked ||
            source.Import.Reactions.Any(r=>r.Joint!=source.Joint.JointId)||
            !double.IsFinite(source.Joint.GlobalXM)||!double.IsFinite(source.Joint.GlobalYM)||!double.IsFinite(source.Joint.GlobalZM)||
            source.Catalog.ModelSha256.Length!=64||source.Catalog.ModelSha256.Any(c=>!Uri.IsHexDigit(c)))
            throw new ArgumentException("ETABS import, exact locked source and joint provenance did not agree.");
        // A bearing-only screen may use SLS alone, but an exported foundation design
        // handoff must include explicit strength and service cases from the reviewed roster.
        var reactions=source.Import.Reactions;
        if(reactions.Count is <2 or >30 ||
            !reactions.Any(r=>r.SourceDefinition.Classification==LoadCombinationType.Service)||
            !reactions.Any(r=>r.SourceDefinition.Classification==LoadCombinationType.Ultimate))
            throw new ArgumentException("SAFE handoff requires at least one explicitly selected SLS and one ULS combination.");
        var requests=EtabsExplicitAssignments.Build(source.Catalog,reactions.Select(r=>
            new EtabsCombinationAssignment(r.SourceDefinition.Name,r.SourceDefinition.Classification)).ToArray());
        var (force,length)=source.Import.Model.Units switch
        {
            "kN_m_C"=>(1d,1d),"kN_mm_C"=>(1d,.001d),"kN_cm_C"=>(1d,.01d),
            "N_m_C"=>(.001d,1d),"N_mm_C"=>(.001d,.001d),"N_cm_C"=>(.001d,.01d),
            _=>throw new ArgumentException("Unsupported source units.")
        };
        if(!Version.TryParse(source.Import.Model.ProductVersion,out var version)||version.Major!=24)
            throw new ArgumentException("SAFE handoff requires verified ETABS 24 results.");
        for(int i=0;i<reactions.Count;i++)
        {
            var reaction=reactions[i];var row=reaction.SourceRow;
            double[] raw=[-row.F1*force,-row.F2*force,row.F3*force,-row.M1*force*length,-row.M2*force*length,-row.M3*force*length];
            double[] converted=[reaction.FxKn,reaction.FyKn,reaction.FzCompressionKn,reaction.MxKnM,reaction.MyKnM,reaction.MzKnM];
            if(reaction.SourceDefinition!=requests[i]||row.Source!=requests[i].Name||row.Joint!=source.Joint.JointId||
                string.IsNullOrWhiteSpace(row.Element)||!row.LocalAxesAreGlobal||!row.VerticalDisplacementRestrained||
                !(string.IsNullOrWhiteSpace(row.StepType)||row.StepType=="Single Value")||row.Step!=0||
                raw.Any(v=>!double.IsFinite(v))||!raw.SequenceEqual(converted))
                throw new ArgumentException("Imported reaction identity, concurrent row, axes, or unit conversion does not match the reviewed catalog.");
        }
        var actions=Actions(source);
        if(actions.Any(a=>a.Stage==LoadCombinationType.Ultimate)&&
            (explicitlySuppliedUlsUniformKpa is not { } uls||!double.IsFinite(uls)||uls<0))
            throw new ArgumentException("Enter the precombined ULS uniform additional pressure explicitly (enter 0 only if intended).");
        var size=ConstrainedFootingSize.Select(input,criteria,actions);
        if(size.Selection is not { } selection)
            throw new InvalidOperationException("No accepted sizing result; SAFE handoff not generated.");
        var cases=size.SignedActions.Select(a=>new Case(a.Source.Name,a.Source.Stage==LoadCombinationType.Service?"SLS":"ULS",
            1,true,new(a.Source.Fx,a.Source.Fy,-a.Source.DownwardP),new(a.Source.Mx,a.Source.My,a.Source.Mz),
            new(a.MxAtBase,a.MyAtBase,a.MzAtBase),a.Source.Stage==LoadCombinationType.Service?
                criteria.AdditionalGrossPressureKpa:explicitlySuppliedUlsUniformKpa!.Value)).ToArray();
        var j=source.Joint;
        return new(1,"kN,m,kPa","GlobalRH_ZUp",new(source.Catalog.Model.ProductVersion,source.Catalog.ModelSha256,j.JointId,
            j.GlobalXM,j.GlobalYM,j.GlobalZM,source.Import.ReadUtc),
            new(selection.LengthX,selection.WidthY,input.ThicknessM,j.GlobalXM-input.JointOffsetX,j.GlobalYM-input.JointOffsetY,
                j.GlobalZM-input.JointHeightAboveBaseM,input.ColumnX,input.ColumnY),new(ks,true,criteria.RequireNoUplift),
            material,analysis,Array.AsReadOnly(cases),"BOUNDED_SLS_SIZE_ACCEPTED","NOT_CHECKED");
    }

    public static IReadOnlyList<ConstrainedFootingSize.Action> Actions(BoundFootingSource source)
        => Array.AsReadOnly(source.Import.Reactions.Select(r=>new ConstrainedFootingSize.Action(r.SourceDefinition.Name,
            r.SourceDefinition.Classification,r.FxKn,r.FyKn,r.FzCompressionKn,r.MxKnM,r.MyKnM,r.MzKnM)).ToArray());

    private static bool Positive(double x)=>double.IsFinite(x)&&x>0;
}
