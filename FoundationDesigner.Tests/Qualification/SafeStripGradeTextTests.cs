using System.Security.Cryptography;
using System.Text;
using FoundationDesigner.ETABS;
using Xunit;

namespace FoundationDesigner.Tests.Qualification;

public class SafeStripGradeTextTests
{
    private static string Template => """
TABLE:  "PROGRAM CONTROL"
   ProgramName=SAFE   Version=22.7.0   CurrUnits="N, mm, C"   ConcSlbCode="IS 456:2000"
TABLE:  "MATERIAL PROPERTIES - REBAR DATA"
   Material=Default   Fy=413.685   Fu=620.528
   Material=Reviewed415   Fy=415   Fu=485
   Material=Reviewed500   Fy=500.00000000000006   Fu=550
TABLE:  "CONCRETE SLAB DESIGN OVERWRITES - STRIP BASED"
   "Strip Name"=XA   "Strip Layer"=A   "Strip Design Type"="Column Strip"   Design?=Yes   "Ignote PT?"=No   "Rebar Material"=Default   "Cover Specification Type"="From Preferences"   LLRF=1
   "Strip Name"=YB   "Strip Layer"=B   "Strip Design Type"="Column Strip"   Design?=Yes   "Ignote PT?"=No   "Rebar Material"=Default   "Cover Specification Type"="From Preferences"   LLRF=1
TABLE:  "STRIP OBJECT CONNECTIVITY"
   Name=XA   "Strip Start Point"=N1   "Segment End Point"=N2   "Start Width Left"=500   "Start Width Right"=500   "End Width Left"=500   "End Width Right"=500   "Auto Widen"=No   Layer=A
   Name=YB   "Strip Start Point"=N3   "Segment End Point"=N4   "Start Width Left"=500   "Start Width Right"=500   "End Width Left"=500   "End Width Right"=500   "Auto Widen"=No   Layer=B
TABLE:  "MISC"
   Other="unchanged   Default"
END TABLE DATA
""";
    private static byte[] Bytes(string s)=>Encoding.Latin1.GetBytes(s);
    private static SafeStripGradeText.Request Request(byte[] source,int grade=500)=>new(
        Convert.ToHexString(SHA256.HashData(source)),grade==500?"Reviewed500":"Reviewed415",grade,grade==500?550:485,
        [new("XA","A","N1","N2",500,500,500,500,false),new("YB","B","N3","N4",500,500,500,500,false)]);

    [Theory,InlineData(415),InlineData(500)]
    public void ChangesOnlyTwoMaterialTokens(int grade)
    {
        string sample=Template.ReplaceLineEndings("\r\n").Replace("unchanged","préservé");
        var source=Bytes(sample);
        var request=Request(source,grade);
        byte[] output=SafeStripGradeText.Transform(source,request);
        Assert.Equal(Bytes(sample.Replace("\"Rebar Material\"=Default","\"Rebar Material\"="+request.Material)),output);
        Assert.Equal(Bytes(sample),source);
    }

    [Theory]
    [InlineData("N, mm, C","kN, m, C")]
    [InlineData("Fy=500.00000000000006","Fy=420")]
    [InlineData("Layer=B","Layer=A")]
    [InlineData("End Width Left\"=500","End Width Left\"=501")]
    [InlineData("Strip Name\"=YB","Strip Name\"=XA")]
    [InlineData("LLRF=1","LLRF=1 LLRF=1")]
    [InlineData("TABLE:  \"MISC\"","TABLE:  \"PROGRAM CONTROL\"")]
    [InlineData("TABLE:  \"MISC\"","TABLE:  \"SLAB REBAR OBJECT GEOMETRY\"")]
    public void RejectsUnreviewedOrAmbiguousInputs(string oldValue,string newValue)
    {
        byte[] b=Bytes(Template.Replace(oldValue,newValue));
        Assert.Throws<InvalidDataException>(()=>SafeStripGradeText.Transform(b,Request(b)));
    }

    [Fact]
    public void NeverOverwritesAnExistingOutputOrAChangedSource()
    {
        string dir=Path.Join(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            var source=Path.Join(dir,"seed.$sf");var output=Path.Join(dir,"new.f2k");
            byte[] b=Bytes(Template);File.WriteAllBytes(source,b);
            var r=Request(b);var report=SafeStripGradeText.CreateNew(source,output,r);
            Assert.False(report.AutomaticImportVerified);
            var first=File.ReadAllBytes(output);
            Assert.Throws<IOException>(()=>SafeStripGradeText.CreateNew(source,output,r));
            Assert.Equal(first,File.ReadAllBytes(output));Assert.Equal(b,File.ReadAllBytes(source));
            Assert.Throws<InvalidDataException>(()=>SafeStripGradeText.Transform(Bytes(Template+" "),r));
        }finally{Directory.Delete(dir,true);}
    }
}
