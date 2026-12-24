using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using static FoundationDesigner.ETABS.SafeRaftDemandDiagnostics;

namespace FoundationDesigner.Tests.Qualification;

public class SafeRaftDemandDiagnosticsTests
{
    private static (byte[] Raw,FullWidthReview Review) Fixture(bool falsify=false,bool badClosure=false,bool duplicate=false)
    {
        object Row(int mesh,string c,double a,double value,double closure=0)=>new{mesh,@case=c,axis="X",station=a,areaL=18.252,soilL=280.0,downL=280.0+value,netL=value,netR=-value+closure,closure};
        object Compare(string c,double a,double coarse,double refined,string s)=>new{@case=c,axis="X",station=a,coarseNetKn=coarse,refinedNetKn=refined,
            deltaKn=Math.Abs(refined-coarse),limitKn=Math.Max(.01,.01*Math.Max(Math.Abs(refined),Math.Abs(coarse))),status=s,localDesign="NOT_CHECKED"};
        object[] rows=[Row(832,"SLS",-0.958,1.918992,badClosure?.1:0),Row(2000,"SLS",-0.958,1.965742),Row(832,"SLS",1,-25.102411),Row(2000,"SLS",1,-25.086798)];
        if(duplicate)rows=[..rows,rows[0]];
        var b=JsonSerializer.SerializeToUtf8Bytes(new{scope="full-width vertical free-body external demand diagnostic only",rows,comparison=new[]{
            Compare("SLS",-.958,1.918992,1.965742,falsify?"FULL_WIDTH_EXTERNAL_DEMAND_CONVERGED_ONLY":"NOT_CHECKED_CONVERGENCE"),
            Compare("SLS",1,-25.102411,-25.086798,"FULL_WIDTH_EXTERNAL_DEMAND_CONVERGED_ONLY")}});
        return (b,new(Convert.ToHexString(SHA256.HashData(b)),["SLS"],832,2000,2));
    }
    [Fact] public void KeepsNearCancellationHeldAndNeverPromotesLocalShear()
    {
        var (data,q)=Fixture();var r=VerifyFullWidth(data,q);
        Assert.Equal(1,r.Converged);
        Assert.Equal(1,r.Held);
        Assert.Equal("NOT_CHECKED",r.FiniteBandShear);
        Assert.Equal("NOT_CHECKED",r.Capacity);
        Assert.Equal("NOT_CHECKED_CONVERGENCE",r.Stations.Single(s=>s.StationM==-.958).ExternalDemandStatus);
    }
    [Theory,InlineData(true,false,false),InlineData(false,true,false),InlineData(false,false,true)]
    public void RejectsFalsifiedStatusOrFailedFreeBodyClosureOrDuplicateStation(bool status,bool closure,bool duplicate)
    {
        var (data,q)=Fixture(status,closure,duplicate);
        Assert.Throws<InvalidDataException>(()=>VerifyFullWidth(data,q));
    }
}
