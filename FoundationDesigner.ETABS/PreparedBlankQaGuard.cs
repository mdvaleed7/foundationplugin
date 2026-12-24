namespace FoundationDesigner.ETABS;

/// <summary>Exception route only for the exact synthetic Y-fine QA fixture after an independently archived
/// owned session reset. Not a general model reset/import or production plugin feature.</summary>
public static class PreparedBlankQaGuard
{
    public const string ExactManifestSha256="33DE8BAE9468BBBF7E99B08BCAC6715C4412F6F63183EBD836EA602E9E4F3079";
    private static readonly string[] EmptyKeys=["Point Object Connectivity","Floor Object Connectivity","Wall Object Connectivity","Beam Object Connectivity",
        "Column Object Connectivity","Brace Object Connectivity","Null Area Object Connectivity","Null Line Object Connectivity","Tendon Object Connectivity",
        "Strip Object Connectivity","Slab Rebar Object Geometry","Area Assignments - Area Springs","Frame Assignments - Line Springs","Joint Assignments - Springs",
        "Spring Property Definitions - Area Springs","Spring Property Definitions - Line Springs","Spring Property Definitions - Point Springs","Load Combination Definitions"];
    public static void RequireManifest(string sha)
    {if(!string.Equals(sha,ExactManifestSha256,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Prepared-blank route only permits exact reviewed Y-fine QA manifest.");}
    public static void Verify(string fullPath,string shortPath,bool locked,string units,IReadOnlyList<int> counts,IReadOnlyList<string> patterns,
        IReadOnlyList<string> cases,IReadOnlyList<int> status,IReadOnlyList<string> tableKeys,IReadOnlyList<int> tableTypes,IReadOnlyList<bool> tableEmpty)
    {
        if(fullPath!="(Untitled)"||shortPath!="(Untitled)"||locked||units!="kN_m_C"||counts.Count!=9||counts.Any(n=>n!=0)||
            !patterns.SequenceEqual(new[]{"Dead","Live"})||!cases.SequenceEqual(new[]{"Dead","Live"})||!status.SequenceEqual(new[]{1,1})||
            tableKeys.Count!=tableTypes.Count||tableKeys.Count!=tableEmpty.Count||tableKeys.Count<18||
            tableKeys.Distinct(StringComparer.Ordinal).Count()!=tableKeys.Count)
            throw new ArgumentException("Prepared QA blank identity, rosters or default analysis state failed.");
        foreach(var k in EmptyKeys){int i=tableKeys.ToList().IndexOf(k);if(i<0||tableTypes[i]!=2||!tableEmpty[i])
            throw new ArgumentException("Required exact empty native table missing/nonempty: "+k);}
    }
}
