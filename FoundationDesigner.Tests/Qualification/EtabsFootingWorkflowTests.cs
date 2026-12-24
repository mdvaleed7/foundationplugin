using FoundationDesigner.Core.Models;
using FoundationDesigner.ETABS;
using F=FoundationDesigner.Core.Analysis.ConstrainedFootingSize;

namespace FoundationDesigner.Tests.Qualification;

public sealed class EtabsFootingWorkflowTests
{
    private static readonly F.Geometry Grid=new(new(1.5,2.5,.5),new(2,2,.5),.5,.4,.4,0,0,0);
    private static readonly F.Criteria Gross=new(F.BearingBasis.Gross,140,0,null,false,true,.01,null,null);
    private static F.Action Sls(string name,double p,double mx,double my)=>new(name,LoadCombinationType.Service,0,0,p,mx,my,0);

    [Fact]
    public void CatalogRequiresExplicitDistinctAssignmentsAndTechnicalReadinessRatherThanNameGuess()
    {
        var entries=new[]{
            new EtabsDefinedCombination("ULS-looking-name",0,true,CombinationAvailability.Ready,new[]{new EtabsLoadTerm("Dead","LoadCase",1d)}),
            new EtabsDefinedCombination("service-looking-name",0,true,CombinationAvailability.Ready,new[]{new EtabsLoadTerm("Dead","LoadCase",1d)}),
            new EtabsDefinedCombination("Envelope",1,true,CombinationAvailability.UnsupportedType,new[]{new EtabsLoadTerm("Dead","LoadCase",1d)}),
            new EtabsDefinedCombination("Unselected",0,false,CombinationAvailability.NotOutputSelected,new[]{new EtabsLoadTerm("Dead","LoadCase",1d)})};
        var catalog=new EtabsCombinationCatalog(new("test.edb","24.0.0","kN_m_C",true),"example",entries);
        var requests=EtabsExplicitAssignments.Build(catalog,new[]{
            new EtabsCombinationAssignment(entries[0].Name,LoadCombinationType.Service),
            new EtabsCombinationAssignment(entries[1].Name,LoadCombinationType.Ultimate)});
        Assert.Equal(LoadCombinationType.Service,requests[0].Classification);
        Assert.Equal(LoadCombinationType.Ultimate,requests[1].Classification);
        Assert.Throws<ArgumentException>(()=>EtabsExplicitAssignments.Build(catalog,new[]{
            new EtabsCombinationAssignment(entries[0].Name,LoadCombinationType.Service),
            new EtabsCombinationAssignment(entries[0].Name,LoadCombinationType.Ultimate)}));
        Assert.Throws<InvalidOperationException>(()=>EtabsExplicitAssignments.Build(catalog,new[]{new EtabsCombinationAssignment("Envelope",LoadCombinationType.Ultimate)}));
        Assert.Throws<InvalidOperationException>(()=>EtabsExplicitAssignments.Build(catalog,new[]{new EtabsCombinationAssignment("Unselected",LoadCombinationType.Service)}));
        Assert.Throws<ArgumentException>(()=>EtabsExplicitAssignments.Build(catalog,new[]{new EtabsCombinationAssignment("invented",LoadCombinationType.Service)}));
    }

    [Theory]
    [InlineData("Skip")]
    [InlineData("unknown")]
    [InlineData("uls")]
    [InlineData("")]
    public void UnrecognizedLimitStateNeverSilentlyBecomesUls(string label)
        =>Assert.Throws<ArgumentException>(()=>EtabsExplicitAssignments.ParseLimitState(label));

    [Fact]
    public void SignedTransferAndBiaxialGoverningServiceSizeAreIndependentOfUltimateAction()
    {
        var transfer=F.Transfer(Grid with {JointOffsetX=.2,JointOffsetY=-.1,JointHeightAboveBaseM=.5},
            Sls("source",500,20,-30) with {Fx=20,Fy=-10,Mz=5});
        Assert.Equal(75,transfer.MxAtBase,9);
        Assert.Equal(80,transfer.MyAtBase,9);
        Assert.Equal(5,transfer.MzAtBase,9);
        var result=F.Select(Grid,Gross,new[]{Sls("Service B",300,-15,10),Sls("Service A",400,30,-20),
            Sls("Not used for sizing",100000,0,0) with{Stage=LoadCombinationType.Ultimate}});
        Assert.Equal(F.SearchStatus.Accepted,result.Status);
        var best=Assert.IsType<F.Candidate>(result.Selection);
        Assert.Equal(2,best.LengthX);
        Assert.Equal(2,best.WidthY);
        Assert.Equal("Service A",best.GoverningBearingCombo);
        var a=Assert.Single(best.Checks.Where(c=>c.Combination=="Service A"));
        Assert.Equal(137.5,a.PeakGrossPressureKpa);
        Assert.Equal(62.5,a.MinimumGrossPressureKpa);
        Assert.Null(a.DownwardSettlementM);
        Assert.Equal(3,result.SignedActions.Count);
    }

    [Fact]
    public void UniaxialPartialContactIsCompressionOnlyAndSeparateNoUpliftPolicyRejectsIt()
    {
        var fixedGrid=Grid with {LengthX=new(2,2,.5)};
        var criteria=Gross with{AllowableKpa=350,RequireNoUplift=false,SpringKnPerM3=20000,SettleLimitM=.018};
        var partial=F.Select(fixedGrid,criteria,new[]{Sls("service",400,0,-240)});
        var p=Assert.Single(partial.Selection!.Checks);
        Assert.Equal(F.ContactStatus.SeparationOrZeroPressure,p.Contact);
        Assert.Equal(0,p.MinimumGrossPressureKpa);
        Assert.Equal(2.4,p.ContactAreaM2!.Value,8);
        Assert.Equal(4000.0/12,p.PeakGrossPressureKpa!.Value,8);
        Assert.Equal(1.0/60,p.DownwardSettlementM!.Value,8);
        Assert.Equal(F.SearchStatus.NoFeasibleCandidate,F.Select(fixedGrid,criteria with{RequireNoUplift=true},new[]{Sls("service",400,0,-240)}).Status);
        Assert.Equal(F.SearchStatus.ContactCoverageIncomplete,F.Select(fixedGrid,criteria,new[]{Sls("service",400,10,-240)}).Status);
        Assert.Equal(F.SearchStatus.NoFeasibleCandidate,F.Select(fixedGrid,criteria,new[]{Sls("service",400,0,-450)}).Status);
    }

    [Fact]
    public void ExplicitNetPressureReferenceAndSettlementRequirementsFailClosed()
    {
        var g=Grid with{LengthX=new(2,2,.5)};
        var c=Gross with{Basis=F.BearingBasis.NetGrossMinusExplicitUniformReference,AllowableKpa=85};
        Assert.Throws<ArgumentException>(()=>F.Select(g,c,new[]{Sls("SLS",400,0,0)}));
        c=c with{ExplicitNetReferenceKpa=20,NetDefinitionAttested=true};
        var r=F.Select(g,c,new[]{Sls("SLS",400,0,0)});
        Assert.Equal(80,Assert.Single(r.Selection!.Checks).DemandAtSpecifiedBasisKpa);
        Assert.Throws<ArgumentException>(()=>F.Select(g,c with{SettleLimitM=.03},new[]{Sls("SLS",400,0,0)}));
        Assert.Throws<ArgumentException>(()=>F.Select(g,c,new[]{Sls("ULS only",400,0,0) with{Stage=LoadCombinationType.Ultimate}}));
    }
}
