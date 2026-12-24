using FoundationDesigner.ETABS;
using A=FoundationDesigner.ETABS.ActualLocalNativeDemand;
using M=FoundationDesigner.ETABS.MultiRaftHandoff;
namespace FoundationDesigner.Tests.Qualification;
public class ActualLocalNativeDemandTests
{
    // Manufactured uniform pressure/zero shear test of recovery plumbing ONLY, not an actual structural demand claim.
    static (PhysicalNativeDefinition.Definition,A.Evidence) Fixture(bool split)
    {
        var ns=new List<M.Node>();for(int i=0;i<=4;i++)for(int j=0;j<=2;j++)ns.Add(new($"{i}:{j}",i-4,j-1,0));
        var ps=new List<M.Panel>();for(int i=0;i<4;i++)for(int j=0;j<2;j++)ps.Add(new($"P{i}:{j}",[$"{i}:{j}",$"{i+1}:{j}",$"{i+1}:{j+1}",$"{i}:{j+1}"],i-3.5,j-.5,1,null));
        var req=new M.Request(null!,[],null!,new(20000,100,true),null!,true,"IncludedInSuppliedActions",[],null!);
        var mp=new M.Plan(req,ns,ps,"","",[],[],"NOT_CHECKED");
        var lc=new ColumnLoadPreview.LoadCase("ULS","ULS","ULS",1,[],ps.Select(p=>new M.PanelPressure(p.Id,10)).ToArray(),80,0,0);
        var loads=new ColumnLoadPreview.Result(req,null!,[],[],[lc],false,"QA");
        var w=new LocalOneWayMeshWitness.Report("XMain","Coarse","3",-1.458,-2,.542,-.5,.5,-4,8,1,1,"PROPOSED_QA_DEPTH_ONLY","NOT_CHECKED");
        var def=new PhysicalNativeDefinition.Definition(mp,loads,null!,[],25,0,[],LocalOneWayWitness:w);
        var es=new List<A.Element>();foreach(var p in ps){
            if(split&&p.Id=="P1:0"){
                es.Add(new(p.Id+"a",p.Id,new[]{0,1,2}.Select(i=>new A.Corner(p.NodeIds[i],10d/6,10)).ToArray()));
                es.Add(new(p.Id+"b",p.Id,new[]{0,2,3}.Select(i=>new A.Corner(p.NodeIds[i],10d/6,10)).ToArray()));
            }else es.Add(new(p.Id,p.Id,p.NodeIds.Select(n=>new A.Corner(n,2.5,10)).ToArray()));
        }
        var native=ns.Select(n=>new A.Node(n.Id,n.X,n.Y,0,-.0005,es.SelectMany(e=>e.Corners).Where(c=>c.NodeId==n.Id).Sum(c=>c.ShellJointForceUpKn))).ToArray();
        return(def,new(new string('a',64),"ULS","Step",1,"kN_m_C",native,es));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void UniformRecoveryAndMixedTriangle(bool split){var(d,e)=Fixture(split);var r=A.Recover(d,e);Assert.Equal(0,r.MainUpKn!.Value,7);Assert.Equal(20,r.SoilUpKn,7);Assert.Equal(20,r.AppliedDownKn,7);Assert.Equal(80,r.GlobalReactionUpKn,7);Assert.StartsWith("NOT_CHECKED",r.DesignStatus);}
    [Fact] public void RejectWrongStepAndSpringReaction(){var(d,e)=Fixture(true);Assert.Throws<ArgumentException>(()=>A.Recover(d,e with{Step=2}));var n=e.Nodes.ToArray();n[0]=n[0] with{ReactionUpKn=0};Assert.Throws<ArgumentException>(()=>A.Recover(d,e with{Nodes=n}));}
    [Fact] public void RejectOverlappingTriangles(){var(d,e)=Fixture(true);var m=e.Elements.ToArray();int k=Array.FindIndex(m,a=>a.Id=="P1:0b");m[k]=m[k] with{Corners=m[k-1].Corners};Assert.Throws<ArgumentException>(()=>A.Recover(d,e with{Elements=m}));}
    [Fact] public void MomentOnlyPlanCannotEnterPriorShearReplay(){var(d,e)=Fixture(false);var w=d.LocalOneWayWitness!;Assert.Throws<ArgumentException>(()=>A.Recover(d with{LocalOneWayWitness=w with{Level="Moment75"}},e));}
}
