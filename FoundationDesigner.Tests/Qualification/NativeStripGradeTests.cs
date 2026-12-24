using FoundationDesigner.ETABS;
using static FoundationDesigner.ETABS.NativeStripGrade;

namespace FoundationDesigner.Tests.Qualification;

public class NativeStripGradeTests
{
    static string[] Fields => ["StripName","StripLayer","DesignType","DoDesign","IgnorePT","RebarMat","CoverType","TopCov","BotCov","LLRF"];
    static string[] Row(string id,string l) => [id,l,"Column Strip","Yes","No","A615Gr60","From Preferences","","","1"];
    static Dictionary<string,string> Roster => new(){{"MR_STRIP_A_001","A"},{"MR_STRIP_B_001","B"}};
    static StripGeometry[] Geometry => Roster.Select(r=>new StripGeometry(r.Key,r.Value,["N1","N2"],[0,1],[0,0],[0,0],[.5,.5],[.5,.5],[.5,.5],[.5,.5],[false,false])).ToArray();
    static NativeTable Source => new(2,Fields,[Row("MR_STRIP_B_001","B"),Row("MR_STRIP_A_001","A")]);
    static Grade Fe500=>new("MR_REVIEWED_REBAR",500,550);
    [Fact] public void MixedLayersChangeOnlyMaterialAndMayReadBackInDifferentOrder()
    {
        var before=Source;var g=Geometry;var plan=Plan(before,g,Roster,Fe500,500);
        Verify(before,plan,plan with{Rows=plan.Rows.Reverse().ToArray()},g,g,Fe500);
        Assert.Equal("B",plan.Rows[0][1]);
        Assert.Equal("A",plan.Rows[1][1]);
        Assert.All(before.Rows,r=>Assert.Equal("A615Gr60",r[5]));
    }
    [Theory]
    [InlineData(1,"None")]
    [InlineData(1,"A")]
    [InlineData(5,"A615Gr60")]
    [InlineData(6,"Specified")]
    public void RejectsNativeLayerLossSilentMaterialFallbackOrOtherMutation(int column,string value)
    {
        var before=Source;var g=Geometry;var plan=Plan(before,g,Roster,Fe500,500);
        var actual=plan.Rows.Select(x=>x.ToArray()).ToArray();actual[0][column]=value;
        Assert.Throws<InvalidOperationException>(()=>Verify(before,plan,plan with{Rows=actual},g,g,Fe500));
    }
    [Fact] public void RejectsExactGeometryAndWidthMutation()
    {
        var before=Source;var g=Geometry;var plan=Plan(before,g,Roster,Fe500,500);
        var changed=g.ToArray();changed[1]=g[1] with{BackRight=[.6,.5]};
        Assert.Throws<InvalidOperationException>(()=>Verify(before,plan,plan,g,changed,Fe500));
    }
    [Fact] public void RejectsPartialOrDuplicateRosterAndMisleadingGradeLabel()
    {
        var b=Source;var g=Geometry;
        Assert.Throws<InvalidOperationException>(()=>Plan(b with{Rows=[b.Rows[0]]},g,Roster,Fe500,500));
        Assert.Throws<InvalidOperationException>(()=>Plan(b with{Rows=[b.Rows[0],b.Rows[0]]},g,Roster,Fe500,500));
        Assert.Throws<InvalidOperationException>(()=>Plan(b,g,Roster,new("Fe500-label-only",415,550),500));
    }
    [Fact] public void ReportsMismatchAndNeverClaimsWriterEvenWithMatchingReadback()
    {
        var b=Source;var g=Geometry;
        var status=Audit(b,g,Roster,Fe500,500);
        Assert.Equal("NOT_CHECKED_NATIVE_STRIP_GRADE_MISMATCH",status.Status);
        Assert.False(status.AutomaticWriterVerified);
        var readback=Plan(b,g,Roster,Fe500,500);
        var match=Audit(readback,g,Roster,Fe500,500);
        Assert.Equal("NATIVE_STRIP_GRADE_READBACK_MATCHED",match.Status);
        Assert.False(match.AutomaticWriterVerified);
    }
}
