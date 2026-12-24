using FoundationDesigner.Core.Analysis;
using L=FoundationDesigner.Core.Analysis.ReviewedLocalRaftShear;
using C=FoundationDesigner.Core.Analysis.Is456RaftSectionChecks;
namespace FoundationDesigner.Tests.Qualification;
public class ReviewedLocalRaftShearTests
{
    static readonly L.Band B=new("QA-BAND","X","Bottom",600,0,1000,30,500,25,100,
        Enumerable.Range(0,16).Select(i=>new L.Bar($"B{i}",40+60*i,16,50,0,true)).ToArray(),"synthetic explicit bar coordinates","synthetic continued steel only",true);
    static readonly L.LocalDemand Q=new("QA-BAND","QA_ULS","Concurrent Step 1",new string('A',64),542,200,250,75,25,true,true,true,"synthetic local result","independent synthetic local boundary balance","ULS",true);
    static readonly C.OneWayReference R=new(30,.5,.5,3.5,"Previously reviewed M30 IS456 scalar only",true);
    [Fact] public void LocalPositiveAndNegativeDemandCompareSeparately(){
        var x=L.Evaluate(B,Q,R);Assert.Equal("WITHIN_LOCAL_SECTION_ONLY",x.Status);Assert.Equal(542,x.Dmm);Assert.Equal(3216.9908772759,x.AsMm2!.Value,7);Assert.Equal(200000d/542000,x.TauMpa!.Value,9);
        var f=L.Evaluate(B,Q with{RecoveredSignedKn=-300,IndependentExternalDownKn=-200,IndependentSoilUpKn=75,SignedOtherBoundaryDownKn=-25},R);Assert.Equal("FAIL_LOCAL_SECTION",f.Status);Assert.Equal(300000d/542000,f.TauMpa!.Value,9);
    }
    [Fact] public void RejectsUnverifiedLocalDemandAndSteel(){
        Assert.Equal("NOT_CHECKED",L.Evaluate(B,Q with{OtherBoundaryFlowsVerified=false},R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B,Q with{Classification="SLS"},R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B,Q with{TensionFaceVerified=false},R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B,Q with{ExactLocalWidthVerified=false},R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B,Q with{SignedOtherBoundaryDownKn=0},R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B,Q with{CutDistanceFromFaceMm=526},R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B with{Bars=B.Bars.Select((r,i)=>i==0?r with{DevelopedAtCut=false}:r).ToArray()},Q,R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B with{Bars=B.Bars.Select((r,i)=>i==0?r with{TransverseCenterMm=1}:r).ToArray()},Q,R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B with{Bars=B.Bars.Select((r,i)=>i==1?r with{TransverseCenterMm=45}:r).ToArray()},Q,R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B with{Bars=B.Bars.Select((r,i)=>i==1?r with{BehindCoverMm=16}:r).ToArray()},Q,R).Status);
        Assert.Equal("NOT_CHECKED",L.Evaluate(B with{Bars=B.Bars.Take(10).ToArray()},Q,R).Status);
    }
}
