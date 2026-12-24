using FoundationDesigner.Core.Analysis;
using static FoundationDesigner.Core.Analysis.RaftServiceScreen;

namespace FoundationDesigner.Tests.Qualification;

public sealed class RaftServiceScreenTests
{
    [Fact]
    public void ScreensOnlyNamedServiceCaseWithCorrectBasisAndExplicitInputLimits()
    {
        var r=FreeEdgeRaft.Solve(new(6,4,.2,25e6,0,20000,new[]{new FreeEdgeRaft.Patch(-3,3,-2,2,40)}));
        Assert.All(r.Samples,p=>Assert.True(p.PressureKpa<=r.PolynomialUpperPressureKpa+1e-7));
        Assert.InRange(Math.Abs(r.PolynomialUpperPressureKpa-40),0,1e-7);
        Assert.InRange(Math.Abs(r.PolynomialUpperDownM-.002),0,1e-10);
        var b=new Basis("SLS-1",Stage.Service,BearingBasis.GrossAttested,50,.003);
        var ok=Evaluate(r,b);
        Assert.Equal(Status.WithinComputedFieldBound,ok.Bearing.Status);
        Assert.Equal(Status.WithinComputedFieldBound,ok.Settlement.Status);
        var exceeded=Evaluate(r,b with {AllowableBearingKpa=39,AllowableDownwardSettlementM=.0019});
        Assert.Equal(Status.ExceedsAtSample,exceeded.Bearing.Status);
        Assert.Equal(Status.ExceedsAtSample,exceeded.Settlement.Status);
        Assert.Equal(Status.NotChecked,Evaluate(r,b with {Bearing=BearingBasis.Unspecified}).Bearing.Status);
        Assert.Equal(Status.NotChecked,Evaluate(r,b with {Bearing=BearingBasis.NetUnsupported}).Bearing.Status);
        Assert.Equal(Status.NotChecked,Evaluate(r,b with {LimitState=Stage.Ultimate}).Settlement.Status);
        Assert.Equal(Status.NotChecked,Evaluate(r,b with {CombinationName=" "}).Settlement.Status);
        Assert.Equal(Status.NotChecked,Evaluate(r,b with {AllowableDownwardSettlementM=double.NaN}).Settlement.Status);
        Assert.Equal(Status.NotChecked,Evaluate(r,b with {AllowableBearingKpa=null}).Bearing.Status);
    }

    [Fact]
    public void RangeBetweenReportedMaximumAndConservativeFieldBoundIsNotAPass()
    {
        var r=FreeEdgeRaft.Solve(new(6,4,.2,25e6,0,20000,new[]{new FreeEdgeRaft.Patch(-3,0,-2,2,40),
            new FreeEdgeRaft.Patch(0,3,-2,2,50)}));
        double observed=r.Samples.Max(p=>p.PressureKpa);
        Assert.True(r.PolynomialUpperPressureKpa-observed>1e-6);
        double lim=(observed+r.PolynomialUpperPressureKpa)/2;
        var result=Evaluate(r,new Basis("SLS-ECC",Stage.Service,BearingBasis.GrossAttested,lim,lim/20000));
        Assert.Equal(Status.Inconclusive,result.Bearing.Status);
        Assert.Equal(Status.Inconclusive,result.Settlement.Status);
    }
}
