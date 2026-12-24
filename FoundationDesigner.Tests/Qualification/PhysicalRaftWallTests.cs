using FoundationDesigner.Core.Analysis;
using P=FoundationDesigner.Core.Analysis.PhysicalRaftRegions;
using W=FoundationDesigner.Core.Analysis.ReviewedWallTransfer;
namespace FoundationDesigner.Tests.Qualification;
public class PhysicalRaftWallTests {
 static readonly P.Region B=new("MAT",new(0,8,0,6),-1,0,"M30",25,"synthetic physical base");
 static readonly P.Region A=new("PAD",new(1,3,2,4),-1,.6,"M30",25,"reviewed physical top elevation");
 [Fact] public void PhysicalPartitionHasNoDuplicateVolumeAndTracksSelfWeight(){
  var p=P.Create(new(B,new[]{A},.7,1,false,"synthetic explicit additional weight"));Assert.Equal(48,p.AreaM2,8);Assert.Equal(50.4,p.VolumeM3,8);Assert.Equal(1260,p.WeightKn,8);Assert.Equal(1260,p.ExplicitAdditionalWeightKn,8);Assert.Equal(14,p.Strips.Count);Assert.Equal((48*4+2.4*2)/50.4,p.CentroidXM,8);Assert.Equal(0,P.Create(new(B,new[]{A},1,1,true,"synthetic source includes weight")).ExplicitAdditionalWeightKn);
  Assert.Throws<ArgumentException>(()=>P.Create(new(B,new[]{A,A with{Id="DUP"}},1,1,false,"synthetic explicit additional weight")));Assert.Throws<ArgumentException>(()=>P.Create(new(B,new[]{A with{BottomM=-.5}},1,1,false,"synthetic explicit additional weight")));Assert.Throws<ArgumentException>(()=>P.Create(new(B,new[]{A with{TopM=-.2}},1,1,false,"synthetic explicit additional weight")));
 }
 static readonly W.Source S=new("WALL","ULS1","ULS","ConcurrentStatic",new(0,0,0),new(4,0,0),.3,new(2,.5,1),new(10,-20,-100),new(5,6,7),"synthetic straight wall","explicit concurrent fixture",true,true);
 [Fact] public void WallSixDofAndEccentricityConservedWithoutDroppingUnsupportedLateral(){
  var p=W.Create(S,1);Assert.Equal(4,p.Loads.Count);Assert.Equal(10,p.TotalForceKn.X,9);Assert.Equal(-20,p.TotalForceKn.Y,9);Assert.Equal(-100,p.TotalForceKn.Z,9);Assert.Equal(-25,p.TotalMomentAtOriginKnM.X,9);Assert.Equal(216,p.TotalMomentAtOriginKnM.Y,9);Assert.Equal(-38,p.TotalMomentAtOriginKnM.Z,9);Assert.False(p.VerticalOnlyEligible);Assert.Equal("NOT_CHECKED_LATERAL_OR_TORSIONAL_PATH",p.NativeStatus);
  var v=W.Create(S with{ForceKn=new(0,0,-100),MomentKnM=new(5,6,0)},.6);Assert.True(v.VerticalOnlyEligible);Assert.Equal(-100,v.TotalForceKn.Z,9);Assert.Equal(-45,v.TotalMomentAtOriginKnM.X,9);Assert.Equal(206,v.TotalMomentAtOriginKnM.Y,9);
  Assert.Throws<ArgumentException>(()=>W.Create(S with{State="Envelope"},1));Assert.Throws<ArgumentException>(()=>W.Create(S with{UniformEquivalentReviewed=false},1));Assert.Throws<ArgumentException>(()=>W.Create(S with{CommonGlobalAxesReviewed=false},1));
 }
}
