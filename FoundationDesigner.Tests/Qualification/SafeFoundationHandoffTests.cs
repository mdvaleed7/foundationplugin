using FoundationDesigner.Core.Models;
using FoundationDesigner.ETABS;
using F=FoundationDesigner.Core.Analysis.ConstrainedFootingSize;

namespace FoundationDesigner.Tests.Qualification;

public sealed class SafeFoundationHandoffTests
{
    [Fact]
    public void ManifestRetainsSignedActionsNativeReferenceAndIndependentFactorOneCases()
    {
        var model=new EtabsModelSnapshot("fixture.edb","24.0.0","kN_m_C",true);
        var catalog=new EtabsCombinationCatalog(model,new string('a',64),new[]{new EtabsDefinedCombination("s",0,true,CombinationAvailability.Ready,new[]{new EtabsLoadTerm("Dead","LoadCase",1d)}),new EtabsDefinedCombination("u",0,true,CombinationAvailability.Ready,new[]{new EtabsLoadTerm("Dead","LoadCase",1.5d)})});
        ImportedEtabsReaction Reaction(string name,LoadCombinationType stage,double p,double mx,double my)
        {
            var key=new EtabsResultRequest(name,EtabsResultKind.LinearAdditiveCombination,stage);
            return new(new("1","E1",name,"Single Value",0,0,0,p,-mx,-my,0,true,true),key,"1",0,0,p,mx,my,0);
        }
        var bound=new BoundFootingSource(catalog,new("1",12,8,2),new(model,DateTimeOffset.UnixEpoch,new[]{
            Reaction("s",LoadCombinationType.Service,400,30,-20),Reaction("u",LoadCombinationType.Ultimate,650,60,-40)}));
        var g=new F.Geometry(new(2,2,.25),new(2,2,.25),.5,.4,.4,0,0,.5);
        var c=new F.Criteria(F.BearingBasis.Gross,160,5,null,false,true,0,20000,null);
        var material=new SafeFoundationHandoff.Material("Test",25000000,.2,0,30);
        var policy=new SafeFoundationHandoff.AnalysisPolicy(true,"IncludedInSuppliedActions");
        Assert.Throws<ArgumentException>(()=>SafeFoundationHandoff.Create(bound,g,c,material,policy,null));
        Assert.Throws<ArgumentException>(()=>SafeFoundationHandoff.Create(bound with {Import=bound.Import with {Reactions=new[]{bound.Import.Reactions[0]}}},g,c,material,policy,8));
        Assert.Throws<ArgumentException>(()=>SafeFoundationHandoff.Create(bound with {Import=bound.Import with {Reactions=new[]{bound.Import.Reactions[0],bound.Import.Reactions[1] with {FzCompressionKn=1}}}},g,c,material,policy,8));
        Assert.Throws<ArgumentException>(()=>SafeFoundationHandoff.Create(bound with {Import=bound.Import with {Reactions=new[]{bound.Import.Reactions[0],bound.Import.Reactions[1] with {SourceDefinition=new("invented",EtabsResultKind.LinearAdditiveCombination,LoadCombinationType.Ultimate)}}}},g,c,material,policy,8));
        var nmm=model with {Units="N_mm_C"};
        var nmmBound=bound with { Catalog=catalog with{Model=nmm}, Import=bound.Import with{Model=nmm,
            Reactions=bound.Import.Reactions.Select(r=>r with {SourceRow=r.SourceRow with {F3=r.SourceRow.F3*1000,
                M1=r.SourceRow.M1*1000000,M2=r.SourceRow.M2*1000000}}).ToArray()}};
        // Independently converted N-mm source rows must yield the same kN-m handoff.
        Assert.Equal(-400,SafeFoundationHandoff.Create(nmmBound,g,c,material,policy,8).IndependentCases[0].ForceGlobalKn.Fz);
        Assert.Throws<ArgumentException>(()=>SafeFoundationHandoff.Create(nmmBound with {Import=nmmBound.Import with
            {Reactions=new[]{nmmBound.Import.Reactions[0],nmmBound.Import.Reactions[1] with {MyKnM=40}}}},g,c,material,policy,8));
        var result=SafeFoundationHandoff.Create(bound,g,c,material,policy,8);
        Assert.True(result.Soil.CompressionOnly);
        Assert.Equal("NOT_CHECKED",result.StructuralDesignStatus);
        Assert.Equal(1.5,result.Geometry.BaseGlobalZM);
        Assert.Equal(12,result.Geometry.CenterGlobalXM);
        Assert.Equal(-400,result.IndependentCases[0].ForceGlobalKn.Fz);
        Assert.Equal(-40,result.IndependentCases[1].MomentAtBaseCenterKnM.My);
        Assert.Equal(5,result.IndependentCases[0].UniformAdditionalDownwardPressureKpa);
        Assert.Equal(8,result.IndependentCases[1].UniformAdditionalDownwardPressureKpa);
        Assert.All(result.IndependentCases,c=>{Assert.True(c.AlreadyCombined);Assert.Equal(1,c.Factor);});
        Assert.Equal(new[]{"SLS","ULS"},result.IndependentCases.Select(a=>a.LimitState));
    }
}
