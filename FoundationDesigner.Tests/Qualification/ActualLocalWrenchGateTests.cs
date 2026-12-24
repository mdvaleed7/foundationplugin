using FoundationDesigner.ETABS;
namespace FoundationDesigner.Tests.Qualification;
public class ActualLocalWrenchGateTests
{
    [Fact] public void AxialEccentricityTranslation()
    {
        var w=ActualLocalWrenchGate.TranslateDatumWrench([100,0,0,0,0,0],[0,0,.3]);
        Assert.Equal(-30,w[4],10);Assert.Equal(100,w[0],10);
        var pure=ActualLocalWrenchGate.TranslateDatumWrench([0,0,0,2,3,4],[5,6,7]);
        Assert.Equal(new double[]{0,0,0,2,3,4},pure);
    }
    [Fact] public void VerticalForceReferenceAndCancellation()
    {
        var w=ActualLocalWrenchGate.TranslateDatumWrench([1.6449233460457058,1.167510266262361,-36.938992153634466,11.046958041778323,76.07714079057237,2.830923333375292],[2.158,0,.3]);
        Assert.Equal(-4.130681280784529,w[4],8);
        Assert.False(ActualLocalWrenchGate.Within([0,0,.03557,0,.7496796896,0],w,.02)[4]);
    }
    [Fact] public void AbsoluteNearZeroAndFixedClosure()
    {
        Assert.True(ActualLocalWrenchGate.Within([.009,0,0,0,0,0],[0,0,0,0,0,0],.01)[0]);
        Assert.False(ActualLocalWrenchGate.Within([.011,0,0,0,0,0],[0,0,0,0,0,0],.01)[0]);
        Assert.Throws<ArgumentException>(()=>ActualLocalWrenchGate.Within(new double[6],new double[6],.05));
    }
    [Fact] public void RejectMalformedOrUnreviewedEvidence()
    {
        Assert.Throws<ArgumentException>(()=>ActualLocalWrenchGate.TranslateDatumWrench([1,2],[0,0,0]));
        Assert.Throws<ArgumentException>(()=>ActualLocalWrenchGate.EvaluateExact(new string('a',64),null!));
    }
}
