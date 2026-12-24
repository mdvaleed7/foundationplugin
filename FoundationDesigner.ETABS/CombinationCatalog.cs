using FoundationDesigner.Core.Models;

namespace FoundationDesigner.ETABS;

public enum CombinationAvailability { Ready, ModelNotLocked, NotOutputSelected, UnsupportedType, UnsupportedTerms, CasesIncomplete, Unreadable }
public sealed record EtabsLoadTerm(string Name, string ItemKind, double Factor);
public sealed record EtabsDefinedCombination(string Name, int? CsiType, bool? SelectedForOutput,
    CombinationAvailability Availability, IReadOnlyList<EtabsLoadTerm> Terms);
public sealed record EtabsCombinationCatalog(EtabsModelSnapshot Model, string ModelSha256,
    IReadOnlyList<EtabsDefinedCombination> Combinations);
public sealed record EtabsCombinationAssignment(string Name, LoadCombinationType Classification);

public static class EtabsExplicitAssignments
{
    public static LoadCombinationType ParseLimitState(string assignment) => assignment switch
    {
        "SLS"=>LoadCombinationType.Service,
        "ULS"=>LoadCombinationType.Ultimate,
        _=>throw new ArgumentException("Assign an exact SLS or ULS label; unrecognized assignments cannot be exported.")
    };
    public static IReadOnlyList<EtabsResultRequest> Build(EtabsCombinationCatalog catalog,
        IReadOnlyList<EtabsCombinationAssignment> assignments)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(assignments);
        if(assignments.Count is <1 or >30 ||
            assignments.Any(a=>a is null||string.IsNullOrWhiteSpace(a.Name)||
              a.Classification is not (LoadCombinationType.Service or LoadCombinationType.Ultimate))||
            assignments.Select(a=>a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=assignments.Count)
            throw new ArgumentException("Select 1–30 distinct combinations and assign each only once to SLS or ULS.");
        if(catalog.Combinations is null || catalog.Combinations.Any(c=>c is null||string.IsNullOrWhiteSpace(c.Name)) ||
            catalog.Combinations.Select(c=>c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=catalog.Combinations.Count)
            throw new ArgumentException("Ambiguous or missing defined combination catalog.");
        var all=catalog.Combinations.ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var result=new List<EtabsResultRequest>();
        foreach(var assignment in assignments)
        {
            if(!all.TryGetValue(assignment.Name,out var combo))
                throw new ArgumentException($"'{assignment.Name}' is not an exact defined combination name in this catalog.");
            if(combo.Availability!=CombinationAvailability.Ready||combo.SelectedForOutput!=true||combo.CsiType!=0||
                combo.Terms is null||combo.Terms.Count==0||combo.Terms.Any(t=>t is null||string.IsNullOrWhiteSpace(t.Name)||
                    t.ItemKind!="LoadCase"||!double.IsFinite(t.Factor))||
                combo.Terms.Select(t=>t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=combo.Terms.Count||
                combo.Terms.All(t=>t.Factor==0))
                throw new InvalidOperationException($"'{assignment.Name}' is not ready ({combo.Availability}); no partial import.");
            result.Add(new(combo.Name,EtabsResultKind.LinearAdditiveCombination,assignment.Classification));
        }
        return result.AsReadOnly();
    }
}
