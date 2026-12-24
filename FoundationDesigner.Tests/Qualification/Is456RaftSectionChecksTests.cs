using FoundationDesigner.Core.Analysis;
using C=FoundationDesigner.Core.Analysis.Is456RaftSectionChecks;

namespace FoundationDesigner.Tests.Qualification;

public sealed class Is456RaftSectionChecksTests
{
    private static readonly C.DesignBasis Adopted = new(C.ConcreteBasis,C.RaftBasis,"ULS verified fixture","ULS",true,true);
    private static readonly C.SteelLayer Layer = new(400,1000,50,0,16,10,30,415,C.TensionFace.Bottom);

    [Fact]
    public void ExplicitBarGeometryAndFaceSignsMatchIndependentStressBlock()
    {
        var s=new RaftDemands.StripMoment(90,200,-110,0,0,0);
        var bottom=C.Flexure(Adopted,Layer,s);
        var top=C.Flexure(Adopted,Layer with{Face=C.TensionFace.Top,OffsetBehindCoverMm=16},s);
        Assert.Equal(C.Outcome.WithinSectionalComparison,bottom.Outcome);
        Assert.Equal(200,bottom.Demand);
        Assert.Equal(110,top.Demand);
        Assert.Equal(342,bottom.EffectiveDepthMm);
        Assert.Equal(326,top.EffectiveDepthMm);
        Assert.Equal(480,bottom.MinimumSteelMm2);
        Assert.Equal(2010.6192983,bottom.SteelMm2!.Value,5);
        Assert.Equal(67.21612015,bottom.NeutralAxisMm!.Value,5);
        Assert.Equal(227.7757825,bottom.Limit!.Value,5);
        Assert.Equal(C.Outcome.NotChecked,C.Flexure(Adopted,Layer,s with{AbsoluteTwistKnM=2}).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.Flexure(Adopted with{Classification="SLS"},Layer,s).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.Flexure(Adopted with{ConcreteEdition="IS 456:2000 unattended"},Layer,s).Outcome);
        Assert.Equal(C.Outcome.ExceedsSectionalComparison,C.Flexure(Adopted,Layer with{DevelopedBars=2},s).Outcome);
    }

    [Fact]
    public void WideBeamAtDRequiresReviewedTableInputsAndExactTensionSteel()
    {
        var r=new C.OneWayReference(30,.5,.5,3.5,"BIS 456: Table 19 M30 with lower pt=.50%; Table 20 M30; independently reviewed benchmark",true);
        var force=new RaftDemands.VerticalFreeBody(200,50,150,.00001);
        var ok=C.OneWay(Adopted,Layer,r,342,force,true);
        Assert.Equal(C.Outcome.WithinSectionalComparison,ok.Outcome);
        Assert.Equal(150000d/(1000*342),ok.Demand!.Value,9);
        Assert.Equal(.5,ok.Limit);
        Assert.Equal(C.Outcome.ExceedsSectionalComparison,C.OneWay(Adopted,Layer,r,342,force with{NetDownKn=200,AppliedDownKn=250},true).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.OneWay(Adopted,Layer,r,171,force,true).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.OneWay(Adopted,Layer,r with{ReviewedLowerPtPercent=.60},342,force,true).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.OneWay(Adopted,Layer,r with{ActualTensionBarsQualify=false},342,force,true).Outcome);
    }

    [Fact]
    public void CsiPn001ReproducesVerifiedBiaxialShearContributionsWithoutInventingTotalTransfer()
    {
        // Actual CSI hand example d, interior rectangular dimensions, V and moment components apportioned to shear.
        // The totals here are explicit synthetic enclosing values to exercise the provenance gate, not published SAFE totals.
        var geometry=new C.Column(300,900,0,0,218,true,"Independent CSI PN-001 interior perimeter effective depth");
        var transferred=new C.TransferShare(-60,45,-25.725,14.272,"Official CSI PN-001 explicitly apportioned shear-only benchmark components at centroid");
        var checkedCase=C.CompareInteriorArithmetic(geometry,30,1126.498,transferred);
        Assert.Equal(C.Outcome.ExceedsSectionalComparison,checkedCase.Outcome);
        Assert.Equal(3272,checkedCase.PerimeterMm);
        Assert.Equal(1.57928546,checkedCase.DirectMpa!.Value,7);
        Assert.InRange(checkedCase.TransferXMpa!.Value,.116,.118);
        Assert.InRange(checkedCase.TransferYMpa!.Value,.095,.097);
        Assert.InRange(checkedCase.PeakMpa!.Value,1.7915,1.7925);
        Assert.InRange(checkedCase.CapacityMpa!.Value,1.1405,1.1415);
        Assert.InRange(checkedCase.PeakMpa.Value/checkedCase.CapacityMpa.Value,1.565,1.575);
        Assert.Equal(C.Outcome.NotChecked,C.CompareInteriorArithmetic(geometry,30,1126.498,transferred with{ShearMxKnM=null}).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.CompareInteriorArithmetic(geometry,30,1126.498,transferred with{ShearMxKnM=0}).Outcome);
    }

    [Fact]
    public void ConcentricInteriorPunchingReusesActualLocalSoilFieldButRejectsNonexistentTransferProof()
    {
        // Exact constant model q=50 kPa over a 6x5 m raft, a formal control fixture (not a project column).
        var patches=new[]{new FreeEdgeRaft.Patch(-3,3,-2.5,2.5,50)};
        var result=FreeEdgeRaft.Solve(new(6,5,.25,25e6,.2,20000,patches));
        var col=new C.Column(300,700,0,0,200,true,"Reviewed fixture depth");
        // The uniform imposed load is balanced locally by equal pressure, so code vertical demand is zero and not forced to a design pass.
        Assert.Equal(C.Outcome.NotChecked,C.InteriorPunching(Adopted,result,col,30,new(0,0,null,null,"")).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.InteriorPunching(Adopted,result,col,30,new(0,30,null,null,"")).Outcome);
        Assert.Equal(C.Outcome.NotChecked,C.InteriorPunching(Adopted,result,col with{LengthMm=6000},30,new(0,0,null,null,"")).Outcome);
        var check=C.CompareInteriorArithmetic(new(300,700,0,0,342,true,"Reviewed depth from project geometry"),30,900,new(0,0,null,null,""));
        Assert.Equal(C.Outcome.WithinSectionalComparison,check.Outcome);
        Assert.Equal(.7813476685,check.DirectMpa!.Value,8);
        Assert.Equal(0,check.TransferXMpa);
    }
}
