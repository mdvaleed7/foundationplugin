using FoundationDesigner.ETABS;
using Xunit;
using static FoundationDesigner.ETABS.NativeRegionRebarReview;

namespace FoundationDesigner.Tests.Qualification;

public class NativeRegionRebarReviewTests
{
    private static (Request, Evidence) Fixture(bool interior=false)
    {
        const string evidence="SAFE22.7-isolated-two-band-archived-native-readback";
        Region[] regions=[new("BASE_REVIEW_WINDOW",600,-2500,4000,-500,0,0,600,"Reviewed Z0 Bottom cardinals and uniform 600-mm physical partition"),
            new("PAD1",-600,-500,600,500,0,0,900,"Reviewed Z0 Bottom cardinals and uniform 900-mm physical partition")];
        Material[] material=[new("MR_REVIEWED_REBAR",500,550)];
        var bas=new Bar("QA_TXT_BASE_TOP_X","BASE_REVIEW_WINDOW","X","Top","A",750,-1500,3750,-1500,500,500,542,16,8,125,material[0].Name,50);
        double y=interior?-250:0,w=interior?200:400,spacing=interior?50:100;
        var pad=new Bar("QA_TXT_PAD1_TOP_X","PAD1","X","Top","A",-550,y,550,y,w,w,842,16,8,spacing,material[0].Name,50);
        NativeBar Native(Bar b,string layer)=>new(b.Name,b.X1Mm,b.Y1Mm,b.X2Mm,b.Y2Mm,b.WidthLeftMm,b.WidthRightMm,b.OffsetMm,b.DiameterMm,b.Count,b.ReportedSpacingMm,"Total Bars",b.MaterialName,layer,201.10000610351562);
        return (new(evidence,regions,[bas,pad],material),new(evidence,"N,mm,C",regions.Select(x=>x with {DatumEvidence="Native Bottom-cardinal/section/point snapshot"}).ToArray(),[Native(bas,"A"),Native(pad,"Other")],material));
    }
    [Fact] public void ExactBoundaryDiagnosticVerifiesGeometryButNeverGrantsDesignCredit()
    {
        var (q,e)=Fixture();var r=Verify(q,e);
        Assert.Equal("VERIFIED_GEOMETRY",r.Status);
        Assert.Equal("NOT_CHECKED",r.NativeStripMapping);
        Assert.Equal("NOT_CHECKED",r.StructuralDesign);
        Assert.Equal("EXACT_REVIEWED_OBJECT_ROSTER_ONLY_NOT_FULL_RAFT",r.Coverage);
        Assert.Equal(842,r.Bars[1].CentreZMm);
        Assert.Equal(50,r.Bars[1].FaceCoverMm);
        Assert.Equal(50,r.Bars[1].LongitudinalEndClearanceMm);
        Assert.Equal("Other",r.Bars[1].NativeLayer);
        Assert.Equal("NATIVE_LABEL_MISMATCH",r.Bars[1].NativeLayerLabelStatus);
        Assert.Equal(8*201.10000610351562,r.Bars[1].NominalBandAreaMm2,8);
    }
    [Fact] public void ExactInteriorDiagnosticDoesNotPassConservative50mmSideScope()
    {
        var (q,e)=Fixture(interior:true);
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e));
        // Diagnostic-only 40 mm envelope criterion: measure actual conservative 42 mm; no design credit.
        q.ReviewedBars[1]=q.ReviewedBars[1] with {MinimumCoverMm=40};
        var r=Verify(q,e);
        Assert.Equal(42,r.Bars[1].PlanEdgeClearanceMm);
        Assert.Equal(50,r.Bars[1].FaceCoverMm);
        Assert.Equal("NOT_CHECKED",r.NativeStripMapping);
    }
    [Fact] public void RejectsTransitionEvenWhenNativeAgreesWithReviewedPlacement()
    {
        var (q,e)=Fixture();
        q.ReviewedBars[1]=q.ReviewedBars[1] with {X2Mm=650};
        e.ActualBars[1]=e.ActualBars[1] with {X2Mm=650};
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e));
    }
    [Fact] public void RejectsNonOrthogonalAndIncorrectDatumOrFace()
    {
        var (q,e)=Fixture();
        q.ReviewedBars[1]=q.ReviewedBars[1] with {Y2Mm=50};
        e.ActualBars[1]=e.ActualBars[1] with {Y2Mm=50};
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e));
        (q,e)=Fixture();
        q.Regions[1]=q.Regions[1] with {TopFromDatumMm=850};
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e));
    }
    [Fact] public void RejectsNativeMaterialAndSpacingMismatch()
    {
        var (q,e)=Fixture();
        e.ActualBars[1]=e.ActualBars[1] with {ReportedSpacingMm=99};
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e));
        (q,e)=Fixture();
        var newGrades=e.ActualMaterials.Select(x=>x with {FyMpa=415}).ToArray();
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e with {ActualMaterials=newGrades}));
    }
    [Fact] public void RejectsDuplicateMissingAndCaseChangedObjects()
    {
        var (q,e)=Fixture();
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e with {ActualBars=[e.ActualBars[0]]}));
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e with {ActualBars=[e.ActualBars[0],e.ActualBars[0]]}));
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e with {ActualBars=[e.ActualBars[0],e.ActualBars[1] with {Name="qa_txt_pad1_top_x"}]}));
    }
    [Fact] public void RejectsOverlappingRegionsAndDuplicateBandGeometry()
    {
        var (q,e)=Fixture();
        var overlap=q.Regions.Select(x=>x.Id=="PAD1"?x with {X1Mm=800,Y0Mm=-510}:x).ToArray();
        Assert.Throws<InvalidOperationException>(()=>Verify(q with {Regions=overlap},e));
        var extra=q.ReviewedBars[1] with {Name="DUPLICATE_BAND"};
        var nativeExtra=e.ActualBars[1] with {Name=extra.Name};
        Assert.Throws<InvalidOperationException>(()=>Verify(q with {ReviewedBars=[..q.ReviewedBars,extra]},e with {ActualBars=[..e.ActualBars,nativeExtra]}));
    }
    [Fact] public void DoesNotInferUnitsOrNonMatchingEvidenceIdentity()
    {
        var (q,e)=Fixture();
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e with {Units="kN,m,C"}));
        Assert.Throws<InvalidOperationException>(()=>Verify(q,e with {EvidenceId="different"}));
    }
    [Fact] public void RegionClassifierAllowsExplicitlyIntendedOtherWithoutGrantingDesign()
    {
        var (q,e)=Fixture();
        q.ReviewedBars[1]=q.ReviewedBars[1] with {ExpectedStripLayer="Other",OtherIntentEvidence="Reviewed separate PAD1 supplemental bar outside A/B roster"};
        var r=Verify(q,e);
        Assert.Equal("VERIFIED_GEOMETRY",r.Status);
        Assert.Equal("INTENTIONAL_OTHER_LABEL_MATCHES_NOT_DESIGN_CREDIT",r.Bars[1].NativeLayerLabelStatus);
        Assert.Equal("NOT_CHECKED",r.NativeStripMapping);
        Assert.Equal("NOT_CHECKED",r.StructuralDesign);
    }
}
