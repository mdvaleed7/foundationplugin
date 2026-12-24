using FoundationDesigner.Core.Meshing;
using M=FoundationDesigner.Core.Meshing.ConformingTensorMesh;
namespace FoundationDesigner.Tests.Qualification;
public class SharedMeshTests
{
    private static M.Request Rect()=>new([new("MAT",0,6,0,4)],[],[],[],[],[],1,.01,10);
    [Fact] public void RectangleRetainsEveryProtectedCoordinateAndIdentityAndConforms()
    {
        var p=M.Create(Rect() with{ProtectedU=[1.13,2],ProtectedV=[1.25],Anchors=[new("J1",2,1.25)],
            RefineU=[new(2,4,.25)],RefineV=[new(1.25,2,.25)]});
        Assert.Contains(1.13,p.U);Assert.Contains(1.25,p.V);Assert.Contains(2,p.U);
        Assert.Equal(24,p.SolidAreaM2,9);Assert.Equal(0,p.VoidAreaM2);
        Assert.True(p.Cells.Count>24);Assert.Equal(p.Cells.Count,p.TensorCellCount);
        Assert.True(p.U.Zip(p.U.Skip(1),(a,b)=>(a,b)).Where(x=>x.a>=2&&x.b<=4).All(x=>x.b-x.a<=.25));
        var n=p.Cells.SelectMany(c=>c.Corners).Where(n=>n.SourceJoint=="J1").Distinct().ToArray();
        Assert.Single(n);Assert.Equal(2,n[0].U);Assert.Equal(1.25,n[0].V);
        Assert.Contains("NOT_CHECKED",p.Status);
    }
    [Fact] public void ExplicitHoleNeverReceivesSolidCellsAndRegionMeasuresSurvive()
    {
        var q=Rect() with{Tiles=[new("LOW",0,6,0,1),new("TOP",0,6,3,4),
            new("LEFT",0,2,1,3),new("RIGHT",4,6,1,3),new("OPEN",2,4,1,3,true)],
            RefineU=[new(0,2,.5)],RefineV=[new(1,3,.5)]};
        var p=M.Create(q);
        Assert.Equal(20,p.SolidAreaM2,9);Assert.Equal(4,p.VoidAreaM2,9);
        Assert.Equal(6,p.AreaByRegion["LOW"],9);Assert.Equal(4,p.AreaByRegion["LEFT"],9);
        Assert.All(p.Cells,c=>Assert.NotEqual("OPEN",c.RegionId));
        Assert.DoesNotContain(p.Cells,c=>c.Corners.All(n=>n.U>=2&&n.U<=4&&n.V>=1&&n.V<=3));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{Tiles=q.Tiles.Where(t=>!t.Void).ToArray()}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{Anchors=[new("IN_HOLE",3,2)]}));
    }
    [Fact] public void OverlapInvalidSliversAmbiguousJointsAndCapsAreRejected()
    {
        var q=Rect();
        Assert.Throws<ArgumentException>(()=>M.Create(q with{Tiles=[new("A",0,6,0,4),new("B",1,2,1,2)]}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{ProtectedU=[.001],MinimumM=.01}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{Anchors=[new("J1",2,2),new("J2",2,2)]}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{MaximumCells=10}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{RefineU=[new(0,6,.001)],MinimumM=.001}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{ProtectedU=[.02],MaximumAspectRatio=2}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{MaximumCells=4097}));
        Assert.Throws<ArgumentException>(()=>M.Create(q with{ProtectedU=[double.NaN]}));
    }
    [Fact] public void PointOnlyConnectionIsNotSilentlyWelded()
    {
        var q=Rect() with{Tiles=[new("A",0,1,0,1),new("V1",1,2,0,1,true),
            new("B",1,2,1,2),new("V2",0,1,1,2,true)]};
        Assert.Throws<ArgumentException>(()=>M.Create(q));
    }
}
