namespace FoundationDesigner.ETABS;

/// <summary>Reports what the native provided-bar layer table actually says, never strip participation.</summary>
public static class SafeProvidedRebarLayerGate
{
    public sealed record Intended(string Name,string Layer,string? OtherIntentEvidence=null);
    public sealed record Observed(string Name,string Layer);
    public sealed record NativeReadback(string ModelEvidenceId,Observed[] ActualRows);
    public sealed record ImportLogSummary(int Errors,int Warnings,int Information);
    public sealed record Finding(string Name,string IntendedLayer,string? NativeLayer,string Status);
    public sealed record Report(string LayerLabelStatus,string NativeStripMapping,string Action,Finding[] Findings);

    public static Report Assess(string expectedEvidenceId,IReadOnlyList<Intended> intended,NativeReadback? native,
        ImportLogSummary? importLog=null)
    {
        // A model-import log, regardless of warning count, cannot establish actual native properties.
        _=importLog;
        if(string.IsNullOrWhiteSpace(expectedEvidenceId)||intended.Count==0||
            intended.Any(x=>string.IsNullOrWhiteSpace(x.Name)||(x.Layer is not ("A" or "B")&&(x.Layer!="Other"||string.IsNullOrWhiteSpace(x.OtherIntentEvidence))))||
            intended.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=intended.Count)
            throw new ArgumentException("Exact unique intended layer roster and model identity required; Other needs explicit reviewed intent.");
        if(native is null||!string.Equals(native.ModelEvidenceId,expectedEvidenceId,StringComparison.Ordinal)||
            native.ActualRows.Length!=intended.Count||
            native.ActualRows.Any(x=>string.IsNullOrWhiteSpace(x.Name)||x.Layer is not ("A" or "B" or "Other"))||
            native.ActualRows.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=native.ActualRows.Length||
            !native.ActualRows.Select(x=>x.Name).ToHashSet(StringComparer.Ordinal).SetEquals(intended.Select(x=>x.Name)))
            return new("NOT_CHECKED_MISSING_OR_AMBIGUOUS_NATIVE_LAYER_READBACK","NOT_CHECKED",
                "Read the actual provided-bar geometry rows from the exact model. An import log or text assignment alone is not proof.",
                intended.Select(x=>new Finding(x.Name,x.Layer,null,"NOT_CHECKED")).ToArray());
        var map=native.ActualRows.ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var findings=intended.Select(x=>new Finding(x.Name,x.Layer,map[x.Name].Layer,
            map[x.Name].Layer==x.Layer?(x.Layer=="Other"?"INTENTIONAL_OTHER_LABEL_MATCHES_NOT_DESIGN_CREDIT":"NATIVE_LABEL_MATCHES_NOT_DESIGN_CREDIT"):"NATIVE_LABEL_MISMATCH")).ToArray();
        bool mismatch=findings.Any(x=>x.Status=="NATIVE_LABEL_MISMATCH");
        bool intentionalOther=findings.Any(x=>x.Status=="INTENTIONAL_OTHER_LABEL_MATCHES_NOT_DESIGN_CREDIT");
        return new(mismatch?"NOT_CHECKED_NATIVE_LAYER_MISMATCH":intentionalOther?"NATIVE_LABELS_VERIFIED_INCLUDING_INTENTIONAL_OTHER_ONLY":"NATIVE_LAYER_LABELS_VERIFIED_ONLY","NOT_CHECKED",
            mismatch?"SAFE text round-trip can silently change Layer A to Other. If an intended label is mismatched, confirm it in native Slab Rebar Object Data, save a distinct reviewed FDB, and read the actual rows after reopening."
                    :intentionalOther?"Intentional Other is a separate provided-bar label. Do not force A/B or credit it as A/B reinforcement. Verify coverage, detailing and actual design response separately.":"Observed labels match. This does not establish strip participation or qualify design or cracking.",
            findings);
    }
}
