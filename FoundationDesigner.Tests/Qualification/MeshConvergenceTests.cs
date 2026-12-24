using M=FoundationDesigner.Core.Meshing.MeshConvergence;
namespace FoundationDesigner.Tests.Qualification;
public class MeshConvergenceTests
{
    static M.Run Run(char mesh,double v,double mx,double my)=>new(new string('A',64),new string(mesh,64),"SAFE22.7",3363,true,true,true,
        [new("C2/ULS/V","kN",v),new("C2/ULS/Mx","kNm",mx),new("C2/ULS/My","kNm",my)]);
    static M.Metric[] Criteria()=>[new("C2/ULS/V","kN",0,.02),new("C2/ULS/Mx","kNm",0,.02),new("C2/ULS/My","kNm",0,.02)];
    [Fact] public void NearLimitMomentConvergenceDoesNotGetRoundedToPass()
    {
        var a=Run('B',188.33533,21.74371891,-41.77226028);
        var b=Run('C',189.34705,22.20534428,-42.00222156);
        var r=M.Compare(a,b,Criteria());
        Assert.Equal("HOLD_MESH_NOT_CONVERGED",r.Status);
        Assert.True(r.Metrics[0].Within);Assert.False(r.Metrics[1].Within);Assert.True(r.Metrics[2].Within);
        Assert.Equal(.0212302859465,r.Metrics[1].RelativeError!.Value,9);
        Assert.Equal("WITHIN_COMPARISON_ONLY",M.Compare(a,b with{Values=[b.Values[0],b.Values[1] with{Value=22.1},b.Values[2]]},Criteria()).Status);
    }
    [Fact] public void RejectsStaleInputSameMeshMissingOrUnsolvedAndHandlesNearZeroExplicitly()
    {
        var a=Run('B',100,0,5);var b=Run('C',100,.01,5);
        Assert.Equal("NOT_CHECKED",M.Compare(a,b with{PhysicalInputSha256=new string('D',64)},Criteria()).Status);
        Assert.Equal("NOT_CHECKED",M.Compare(a,b with{ActualMeshSha256=a.ActualMeshSha256},Criteria()).Status);
        Assert.Equal("NOT_CHECKED",M.Compare(a,b with{RequiredCasesFinished=false},Criteria()).Status);
        Assert.Equal("NOT_CHECKED",M.Compare(a,b with{Values=[b.Values[0],b.Values[1]]},Criteria()).Status);
        Assert.Equal("NOT_CHECKED",M.Compare(a,b with{Values=[b.Values[0],b.Values[1] with{Units="Nmm"},b.Values[2]]},Criteria()).Status);
        var c=Criteria();c[1]=c[1] with{AbsoluteTolerance=.02};
        var r=M.Compare(a,b,c);Assert.Equal("WITHIN_COMPARISON_ONLY",r.Status);Assert.Null(r.Metrics[1].RelativeError);
        Assert.Equal("HOLD_MESH_NOT_CONVERGED",M.Compare(a,b,Criteria()).Status);
    }
}
