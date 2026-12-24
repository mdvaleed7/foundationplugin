using FoundationDesigner.ETABS;
namespace FoundationDesigner.Tests.Qualification;
public class PreparedBlankQaGuardTests
{
    static readonly string[] Keys=["Point Object Connectivity","Floor Object Connectivity","Wall Object Connectivity","Beam Object Connectivity","Column Object Connectivity","Brace Object Connectivity","Null Area Object Connectivity","Null Line Object Connectivity","Tendon Object Connectivity","Strip Object Connectivity","Slab Rebar Object Geometry","Area Assignments - Area Springs","Frame Assignments - Line Springs","Joint Assignments - Springs","Spring Property Definitions - Area Springs","Spring Property Definitions - Line Springs","Spring Property Definitions - Point Springs","Load Combination Definitions"];
    static void Check(int[] counts,bool[] empty,string path="(Untitled)",bool locked=false,string units="kN_m_C",int[]? cases=null)
        =>PreparedBlankQaGuard.Verify(path,path,locked,units,counts,["Dead","Live"],["Dead","Live"],cases??[1,1],Keys,Enumerable.Repeat(2,Keys.Length).ToArray(),empty);
    [Fact] public void ExactFixtureOnly(){PreparedBlankQaGuard.RequireManifest(PreparedBlankQaGuard.ExactManifestSha256);Assert.Throws<ArgumentException>(()=>PreparedBlankQaGuard.RequireManifest(new string('a',64)));}
    [Fact] public void BlankOnly(){Check(new int[9],Enumerable.Repeat(true,Keys.Length).ToArray());Assert.Throws<ArgumentException>(()=>Check(new int[9],Enumerable.Repeat(true,Keys.Length).ToArray(),locked:true));Assert.Throws<ArgumentException>(()=>Check(new int[9],Enumerable.Repeat(true,Keys.Length).ToArray(),path:"SAFE-R1.FDB"));}
    [Fact] public void RejectHiddenObject(){var n=new int[9];n[3]=1;Assert.Throws<ArgumentException>(()=>Check(n,Enumerable.Repeat(true,Keys.Length).ToArray()));var t=Enumerable.Repeat(true,Keys.Length).ToArray();t[10]=false;Assert.Throws<ArgumentException>(()=>Check(new int[9],t));}
    [Fact] public void RejectPriorCaseStateAndUnits(){Assert.Throws<ArgumentException>(()=>Check(new int[9],Enumerable.Repeat(true,Keys.Length).ToArray(),cases:[1,4]));Assert.Throws<ArgumentException>(()=>Check(new int[9],Enumerable.Repeat(true,Keys.Length).ToArray(),units:"N_mm_C"));}
}
