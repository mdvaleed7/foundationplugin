using System.Security.Cryptography;
using System.Text.Json;
using FoundationDesigner.ETABS;
using Xunit;
using static FoundationDesigner.ETABS.SafeRaftDemandArchive;

namespace FoundationDesigner.Tests.Qualification;

public class SafeRaftDemandArchiveTests
{
    private static (byte[] Raw,byte[] Metadata,Review Request) Fixture(string usedCombo="ULS",string layerB="B",bool duplicate=false,string forceUnit="N")
    {
        const string stripDetail="Concrete Slab Design - Flexure and Shear Data",stripSummary="Concrete Slab Design Summary - Flexure and Shear Data",punch="Concrete Slab Design - Punching Shear Data";
        var fields=new[]{"StripObject","Layer","Status","FTopCombo","FTopMoment","FTopArea","FTopAMin","FBotCombo","FBotMoment","FBotArea","FBotAMin","VCombo","VForce","Station","GlobalX","GlobalY"};
        string[] aa=["X","A","OK",usedCombo,"−2".Replace("−","-"),"50","720","ULS","4","230","960","ULS","12000","20","10","20"];
        string[] bb=["Y",layerB,"OK","ULS","-3","750","720","ULS","4","335","720","ULS","-22000","30","10","20"];
        string[][] stations=duplicate?[aa,bb,aa]:[aa,bb];
        object Table(string k,string[] f,string[][] rows)=>new{k,rc=0,n=rows.Length,f,d=rows.SelectMany(r=>r).ToArray()};
        object Units(string key,(string,string)[] f)=>new{key,fields=f.Select(x=>new{key=x.Item1,unit=x.Item2})};
        object[] rows=[
            Table(stripDetail,fields,stations),Table(stripSummary,fields,[aa,bb]),
            Table("Concrete Slab Design Summary - Span Definition Data",["StripObject"],[["X"],["Y"]]),
            Table("Concrete Slab Design Load Combination Data",["ComboType","ComboName"],[["Strength","ULS"]]),
            Table(punch,["Point","GlobalX","GlobalY","Location","Status","Combo","Depth","Perimeter","ShrStrCap","ShrStrMax","Vu","Ratio","Mu2","Mu3","UnbalMu2","UnbalMu3","Gamma_v2","Gamma_v3","ReinfType"],
                [["P","3000","0","Edge","OK","ULS","534","4468","1.37","0.1","-180148","0.07","22000000","-43000000","8000000","-18000000","0.38","0.42","None"]])];
        var r=JsonSerializer.SerializeToUtf8Bytes(new{path="private model",startDesignRc=0,observationsOnly=true,tables=rows,
            typedStripSummary=new{rc=0,rows=2,rectangular=true,fields=new[]{"DesignStripName","Layer"},columns=new[]{new[]{"X","Y"},new[]{"A","B"}}}});
        (string,string)[] areas=[("FTopArea","mm2"),("FBotArea","mm2"),("FTopAMin","mm2"),("FBotAMin","mm2"),("VForce",forceUnit)];
        var m=JsonSerializer.SerializeToUtf8Bytes(new{fieldUnits=new[]{Units(punch,[("Vu","N"),("Depth","mm"),("Perimeter","mm"),("ShrStrMax","MPa"),("ShrStrCap","MPa"),("Mu2","N-mm"),("Mu3","N-mm"),("UnbalMu2","N-mm"),("UnbalMu3","N-mm")]),Units(stripDetail,areas),Units(stripSummary,areas)}});
        return (r,m,new(Convert.ToHexString(SHA256.HashData(r)),Convert.ToHexString(SHA256.HashData(m)),"private model","ULS",[new("X","A"),new("Y","B")],[new("P",3000,0)],stations.Length,2,2));
    }
    [Fact] public void KeepsMomentSteelMinimumAndNativeStatusSeparate()
    {
        var (r,m,q)=Fixture();var read=Verify(r,m,q);
        Assert.Equal("NATIVE_DEMAND_OBSERVED_ONLY",read.Status);
        Assert.Equal(50,read.Strips[0].MaxTopMomentRequiredMm2);
        Assert.Equal(720,read.Strips[0].MaxTopMinimumMm2);
        Assert.Equal(720,read.Strips[0].MaxTopEnvelopeMm2);
        Assert.Equal(750,read.Strips[1].MaxTopEnvelopeMm2);
        Assert.Equal(22,read.Strips[1].MaxNativeIntegratedShearKn);
        Assert.Equal("OK",read.Punching[0].NativeStatus);
        Assert.Equal("NOT_CHECKED",read.OverallDesign);
        Assert.Equal("NOT_CHECKED",read.IndependentPunching);
        Assert.Equal("NOT_CHECKED",read.LocalOneWayShear);
        Assert.Equal("NOT_CHECKED",read.CrackWidth);
    }
    [Fact] public void RejectsWrongComboDirectionDuplicateStationAndUnitEvenWithFreshHashes()
    {
        foreach(var f in new[]{Fixture(usedCombo:"SLS"),Fixture(layerB:"A"),Fixture(duplicate:true),Fixture(forceUnit:"kN")})
            Assert.Throws<InvalidDataException>(()=>Verify(f.Raw,f.Metadata,f.Request));
    }
    [Fact] public void WrongHashAndMissingPunchingColumnAreRejected()
    {
        var (r,m,q)=Fixture();
        Assert.Throws<InvalidDataException>(()=>Verify(r,m,q with {ArchiveSha256=new string('0',64)}));
        Assert.Throws<InvalidDataException>(()=>Verify(r,m,q with {Columns=[new("Q",3000,0)]}));
    }
}
