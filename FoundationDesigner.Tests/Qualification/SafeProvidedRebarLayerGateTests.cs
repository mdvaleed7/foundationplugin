using Xunit;
using static FoundationDesigner.ETABS.SafeProvidedRebarLayerGate;

namespace FoundationDesigner.Tests.Qualification;

public class SafeProvidedRebarLayerGateTests
{
    private const string Model="SAFE22.7-verified-single-row-model";
    private static readonly Intended[] Wanted=[new("1","A")];

    [Fact] public void NoWarningsAndRequestedSourceLayerCannotStandInForNativeReadback()
    {
        var r=Assess(Model,Wanted,null,new(0,0,0));
        Assert.Equal("NOT_CHECKED_MISSING_OR_AMBIGUOUS_NATIVE_LAYER_READBACK",r.LayerLabelStatus);
        Assert.Equal("NOT_CHECKED",r.NativeStripMapping);
        Assert.Null(r.Findings.Single().NativeLayer);
    }
    [Fact] public void AuthenticUneditedRoundTripLosesLayerDespiteCleanLog()
    {
        var r=Assess(Model,Wanted,new(Model,[new("1","Other")]),new(0,0,0));
        Assert.Equal("NOT_CHECKED_NATIVE_LAYER_MISMATCH",r.LayerLabelStatus);
        Assert.Equal("Other",r.Findings.Single().NativeLayer);
        Assert.Equal("NOT_CHECKED",r.NativeStripMapping);
        Assert.Contains("save a distinct reviewed FDB",r.Action);
    }
    [Fact] public void ManualFdbReopenMatchesLabelOnly()
    {
        var r=Assess(Model,Wanted,new(Model,[new("1","A")]));
        Assert.Equal("NATIVE_LAYER_LABELS_VERIFIED_ONLY",r.LayerLabelStatus);
        Assert.Equal("NOT_CHECKED",r.NativeStripMapping);
    }
    [Fact] public void UnrelatedDuplicateAndIncompleteReadbackNeverQualified()
    {
        NativeReadback[] invalid=[
            new("old-model",[new("1","A")]),
            new(Model,[new("2","A")]),
            new(Model,[]),
            new(Model,[new("1","A"),new("1","B")]),
            new(Model,[new("1","")])];
        Assert.All(invalid,x=>Assert.Equal("NOT_CHECKED_MISSING_OR_AMBIGUOUS_NATIVE_LAYER_READBACK",Assess(Model,Wanted,x).LayerLabelStatus));
    }
    [Fact] public void IntentionalOtherIsSeparateAndNotAnABDesignCredit()
    {
        Intended[] reviewed=[new("1","Other","PAD1 supplemental bars kept separate from raft A/B by explicit review")];
        var r=Assess(Model,reviewed,new(Model,[new("1","Other")]),new(0,0,0));
        Assert.Equal("NATIVE_LABELS_VERIFIED_INCLUDING_INTENTIONAL_OTHER_ONLY",r.LayerLabelStatus);
        Assert.Equal("INTENTIONAL_OTHER_LABEL_MATCHES_NOT_DESIGN_CREDIT",r.Findings.Single().Status);
        Assert.Equal("NOT_CHECKED",r.NativeStripMapping);
        Assert.Contains("Do not force A/B",r.Action);
        Assert.Equal("NOT_CHECKED_NATIVE_LAYER_MISMATCH",Assess(Model,reviewed,new(Model,[new("1","A")])).LayerLabelStatus);
        Assert.Throws<ArgumentException>(()=>Assess(Model,[new("1","Other")],new(Model,[new("1","Other")])));
    }
}
