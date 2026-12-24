using R=FoundationDesigner.Core.Analysis.ReviewedRaftDesign;
using C=FoundationDesigner.Core.Analysis.Is456RaftSectionChecks;
using FoundationDesigner.Core.Analysis;

namespace FoundationDesigner.Tests.Qualification;
public sealed class ReviewedRaftDesignTests
{
    internal static R.Request Fixture()
    {
        var mats=(from dir in new[]{"X","Y"} from face in new[]{C.TensionFace.Top,C.TensionFace.Bottom}
            select new R.Mat(dir,new(400,2000,50,dir=="X"?0:16,16,19,30,415,face),100,100,20)).ToArray();
        var basis=new C.OneWayReference(30,.5,.5,3.5,"Reviewed M30 fixture reference",true);
        var cuts=(from dir in new[]{"X","Y"} from side in new[]{"Negative","Positive"}
            select new R.Cut(dir,side,C.TensionFace.Bottom,dir=="X"?342:326,basis,new(300,50,250,0),true)).ToArray();
        RaftDemands.StripMoment M(double pos,double neg)=>new(pos-neg,pos,-neg,0,0,0);
        R.Case U(string name,double x,double xn,double y,double yn)=>new(name,"ULS","INDEPENDENT_REVIEWED_CONCURRENT_DEMAND",new string('a',64),true,
            M(x,xn),M(y,yn),cuts,new(new(900,300,600,0),new(0,0,null,null,""),true),null);
        var cracks=mats.Select(m=>new R.Crack(m.Direction,m.Steel.Face,150,100,m.Direction=="X"&&m.Steel.Face==C.TensionFace.Top?.0008:.0005,.1,
            "Independent synthetic service stress and geometry; not a SAFE-native value.")).ToArray();
        var sls=new R.Case("S1","SLS","INDEPENDENT_REVIEWED_CONCURRENT_DEMAND",new string('b',64),true,null,null,null,null,cracks);
        return new(C.ConcreteBasis,C.RaftBasis,true,true,2000,2000,400,new(300,700,0,0,334,true,"Layer centroid review"),30,
            new R.Roster[]{new("U1","ULS"),new("U2","ULS"),new("S1","SLS")},mats,new[]{U("U1",200,100,100,200),U("U2",150,250,300,110),sls});
    }
    [Fact]
    public void ConcurrentEnvelopeUsesDifferentSignedGoverningCasesAndChecksPhysicalLayout()
    {
        var r=R.Run(Fixture());
        Assert.Equal("NOT_CHECKED",r.OverallDesign);
        Assert.All(r.Results.Where(x=>x.Check=="Layout"),x=>Assert.Equal("WithinSectionalComparison",x.Status));
        R.Row Row(string check,string key)=>r.Results.Single(x=>x.Check==check&&x.Key==key);
        Assert.Equal("U1",Row("Flexure","X-Bottom").GoverningCase);
        Assert.Equal(200,Row("Flexure","X-Bottom").Demand);
        Assert.Equal("U2",Row("Flexure","X-Top").GoverningCase);
        Assert.Equal(250,Row("Flexure","X-Top").Demand);
        Assert.Equal("U2",Row("Flexure","Y-Bottom").GoverningCase);
        Assert.Equal("U1",Row("Flexure","Y-Top").GoverningCase);
        Assert.Equal(250000.0/684000,Row("One-way shear","X-Positive").Demand!.Value,9);
        Assert.Equal("WithinSectionalComparison",Row("Punching","Interior").Status);
        Assert.Equal(.09152964412,Row("Annex F crack","X-Bottom").Demand!.Value,9);
        Assert.Equal(.1464474306,Row("Annex F crack","X-Top").Demand!.Value,9);
        Assert.Equal("ExceedsSectionalComparison",Row("Annex F crack","X-Top").Status);
    }
    [Fact]
    public void MissingRosterWrongBasisUnverifiedMomentsAndUnsupportedCrackInputsFailClosed()
    {
        var input=Fixture();
        Assert.Equal("Case coverage",Assert.Single(R.Run(input with{Cases=input.Cases.Take(2).ToArray()}).Results).Check);
        Assert.Equal("Applicability",Assert.Single(R.Run(input with{ConcreteEdition="unreviewed"}).Results).Check);
        var u2=input.Cases[1] with{Punching=input.Cases[1].Punching! with{Transfer=new(30,0,null,null,"")}};
        var sls=input.Cases[2] with{Cracks=input.Cases[2].Cracks!.Select(x=>x with{ServiceSteelStressMpa=350}).ToList()};
        var result=R.Run(input with{Cases=new[]{input.Cases[0],u2,sls}});
        Assert.Equal("NotChecked",result.Results.Single(x=>x.Check=="Punching").Status);
        Assert.Contains(result.IndividualCaseChecks,x=>x.Check=="Punching"&&x.GoverningCase=="U1"&&x.Status=="WithinSectionalComparison");
        Assert.All(result.Results.Where(x=>x.Check=="Annex F crack"),x=>Assert.Equal("NotChecked",x.Status));
    }
}
