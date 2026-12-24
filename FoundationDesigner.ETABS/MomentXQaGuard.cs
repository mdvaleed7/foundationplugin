namespace FoundationDesigner.ETABS;
/// <summary>Exact reviewed actual synthetic X transverse-wrench diagnostic only.
/// Existing physical model and segmented Y routes remain unchanged; no design or capacity credit.</summary>
public static class MomentXQaGuard
{
    public const string CoarseManifestSha = "B53815C57A210CAAC7C54DF946A08F7B01F9196AE6350DCF2CD149F98A3A80EE";
    public const string FineManifestSha = "5990D54BC43FF458743168790FD6E7DEE4780A5BE85C6349BAD0C52B985EDCC5";
    public const string ManufacturedFourWitnessReportSha = "4BF26DFE1F26F8D3949EDB36DF0108C671F52F1DA871A0715150D6C4C9EDD4EF";
    static bool Near(double? value,double expected)=>value is double n && double.IsFinite(n) && Math.Abs(n-expected)<=1e-10;
    public static void Require(string sha,LocalOneWayMeshWitness.Report? witness)
    {
        if (witness is null || witness.Family!="XMain" || witness.Joint!="3" || witness.Segment is not null || witness.DepthStatus!="PROPOSED_QA_DEPTH_ONLY" ||
            witness.RefinedTransverseFromM != -.6 || witness.RefinedTransverseToM != .6 ||
            !(sha.Equals(CoarseManifestSha,StringComparison.OrdinalIgnoreCase) && witness.Level=="Moment75" && Near(witness.MaximumTransverseDualM,.075) && witness.PlannedPanels==3024 ||
              sha.Equals(FineManifestSha,StringComparison.OrdinalIgnoreCase) && witness.Level=="Moment37p5" && Near(witness.MaximumTransverseDualM,.0375) && witness.PlannedPanels==3808))
            throw new ArgumentException("Only exact independently reviewed synthetic XMain 75/37.5mm manifests allowed; native Y segments remain blocked.");
    }
}
