using FoundationDesigner.ETABS;
using R=FoundationDesigner.ETABS.NativeProvidedRebarReview;
namespace FoundationDesigner.Tests.Qualification;
public class NativeProvidedRebarTests
{
    static readonly string Sha=new('A',64);
    static readonly R.Request Q=new("synthetic.fdb",Sha,true,"MAT",.4,0,.05,.05,"QA_FE415_REBAR","16","Layer B",[
        new("QA_X_BOTTOM","X","Bottom",.05,2,3.95,2,.5,.5,8,.125),new("QA_X_TOP","X","Top",.05,2,3.95,2,.5,.5,8,.125),
        new("QA_Y_BOTTOM","Y","Bottom",2,.05,2,3.95,.5,.5,8,.125),new("QA_Y_TOP","Y","Top",2,.05,2,3.95,.5,.5,8,.125)],
        [new("QA_X_1M","A"),new("QA_Y_1M","B")],"Synthetic exact shape reproduces verified positive fixture table fields; not actual project evidence.");
    static R.Table Table(string name,int v,string[] fields,string?[][] rows,string[] metres)=>new(name,v,rows.Length,fields,rows.SelectMany(x=>x).ToArray(),fields.ToDictionary(x=>x,x=>metres.Contains(x)?"m":""));
    static readonly R.Evidence E=new(Sha,"22.7.0","kN_m_C","IS 456:2000",true,"MAT",.4,0,"Middle",true,"QA_FE415_REBAR",415,.016,Math.PI*.016*.016/4,[
        Table(R.GeometryTable,2,["Name","X1","Y1","X2","Y2","VertOffset","WidthLeft","WidthRight","Layer","GUID"],[
            ["QA_X_BOTTOM",".05","2","3.95","2","-.142",".5",".5","A",null], ["QA_X_TOP",".05","2","3.95","2",".142",".5",".5","A",null],
            ["QA_Y_BOTTOM","2",".05","2","3.95","-.126",".5",".5","B",null], ["QA_Y_TOP","2",".05","2","3.95",".126",".5",".5","B",null]],["X1","Y1","X2","Y2","VertOffset","WidthLeft","WidthRight"]),
        Table(R.AssignmentsTable,1,["Name","RebarSize","Material","BarNumType","TotalBars","MaxSpacing"],Q.Bars.Select(x=>new string?[]{x.Name,"16","QA_FE415_REBAR","Total Bars","8",".125"}).ToArray(),["MaxSpacing"]),
        Table(R.PreferencesTable,4,["CoverTop","CoverBot","BarSize","InnerLayer"],[[".05",".05","16","Layer B"]],["CoverTop","CoverBot"]),
        Table(R.StripTable,2,["StripName","StripLayer","DesignType","DoDesign","RebarMat","CoverType","LLRF"],[["QA_X_1M","A","Column Strip","Yes","QA_FE415_REBAR","From Preferences","1"],["QA_Y_1M","B","Column Strip","Yes","QA_FE415_REBAR","From Preferences","1"]],[])],0,4,0,4);
    static R.Evidence Changed(string key,string field,string value,int row=0){var tables=E.Tables.ToArray();int k=Array.FindIndex(tables,x=>x.Key==key);var t=tables[k];var cells=t.Cells.ToArray();cells[row*t.Fields.Length+Array.IndexOf(t.Fields,field)]=value;tables[k]=t with{Cells=cells};return E with{Tables=tables};}
    [Fact] public void VerifiesBothFacesAndPhysicalDepthButNotRequiredSteelOrDesign(){var result=R.Verify(Q,E);Assert.Equal("PROVIDED_NATIVE_REBAR_DEFINITION_VERIFIED",result.Status);Assert.Equal(4,result.ProvidedBars.Count);Assert.All(result.ProvidedBars.Where(x=>x.Axis=="X"),x=>{Assert.Equal(.05,x.ClearCoverM,9);Assert.Equal(.342,x.EffectiveDepthM,9);});Assert.All(result.ProvidedBars.Where(x=>x.Axis=="Y"),x=>{Assert.Equal(.066,x.ClearCoverM,9);Assert.Equal(.326,x.EffectiveDepthM,9);});Assert.Equal("NOT_CHECKED_REQUIRED_STEEL",result.RequiredReinforcement);Assert.Equal("NOT_CHECKED",result.StructuralDesign);}
    [Fact] public void RejectsNativeDefaultPreferencesAndIndependentBarOrStripMaterialMismatch(){
        Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.PreferencesTable,"BarSize","18")));Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.PreferencesTable,"CoverTop",".075")));
        Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.AssignmentsTable,"Material","A615Gr60",2)));Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.StripTable,"RebarMat","A615Gr60",1)));
        Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.AssignmentsTable,"TotalBars","7")));Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.AssignmentsTable,"MaxSpacing",".15")));
        Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.GeometryTable,"VertOffset","-.142",2)));Assert.Throws<ArgumentException>(()=>R.Verify(Q,Changed(R.GeometryTable,"Layer","A",2)));
        Assert.Throws<ArgumentException>(()=>R.Verify(Q,E with{FyMpa=420}));Assert.Throws<ArgumentException>(()=>R.Verify(Q,E with{BarDiameterM=.018}));Assert.Throws<ArgumentException>(()=>R.Verify(Q,E with{Cardinal="Bottom"}));Assert.Throws<ArgumentException>(()=>R.Verify(Q,E with{ExplicitPointOffsetsAbsent=false}));Assert.Throws<ArgumentException>(()=>R.Verify(Q,E with{ModelSha256=new string('B',64)}));
    }
}
