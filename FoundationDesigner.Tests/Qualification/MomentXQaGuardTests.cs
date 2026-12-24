using FoundationDesigner.ETABS;
namespace FoundationDesigner.Tests.Qualification;
public class MomentXQaGuardTests
{
    static LocalOneWayMeshWitness.Report W(string level,double spacing,int count) => new("XMain",level,"3",2.7,2.158,.542,-.6,.6,-4,count,.02,4,"PROPOSED_QA_DEPTH_ONLY","NOT_CHECKED",null,-.6,.6,spacing);
    [Fact] public void ExactManifestAndReviewedPairOnly()
    {
        MomentXQaGuard.Require(MomentXQaGuard.CoarseManifestSha,W("Moment75",.075,3024));
        MomentXQaGuard.Require(MomentXQaGuard.FineManifestSha,W("Moment37p5",.0375,3808));
        Assert.Throws<ArgumentException>(()=>MomentXQaGuard.Require(MomentXQaGuard.CoarseManifestSha,W("Moment37p5",.0375,3808)));
        Assert.Throws<ArgumentException>(()=>MomentXQaGuard.Require(new string('A',64),W("Moment75",.075,3024)));
        Assert.Throws<ArgumentException>(()=>MomentXQaGuard.Require(MomentXQaGuard.CoarseManifestSha,W("Moment75",.075,3024) with{Family="YSide",Segment=1}));
        Assert.Throws<ArgumentException>(()=>MomentXQaGuard.Require(MomentXQaGuard.FineManifestSha,W("Moment37p5",.0375,3807)));
    }
}
