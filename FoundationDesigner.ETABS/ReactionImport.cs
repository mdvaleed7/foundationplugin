using FoundationDesigner.Core.Models;

namespace FoundationDesigner.ETABS;

public enum EtabsResultKind { LinearStaticCase, LinearAdditiveCombination }

public sealed record EtabsModelSnapshot(string ModelPath, string ProductVersion, string Units, bool Locked);
public sealed record EtabsResultRequest(string Name, EtabsResultKind Kind, LoadCombinationType Classification);
public sealed record EtabsJointReactionRow(string Joint, string Element, string Source, string StepType,
    double Step, double F1, double F2, double F3, double M1, double M2, double M3,
    bool LocalAxesAreGlobal, bool VerticalDisplacementRestrained);

/// <summary>Only reads an already-bound caller-owned analysis model; never changes output setup.</summary>
public interface IEtabsReactionReader
{
    EtabsModelSnapshot ReadSnapshot();
    bool IsFinishedLinearSourceSelected(EtabsResultRequest source);
    IReadOnlyList<EtabsJointReactionRow> ReadExistingJointReactions(string joint);
}

public sealed record ImportedEtabsReaction(EtabsJointReactionRow SourceRow, EtabsResultRequest SourceDefinition,
    string Joint, double FxKn, double FyKn, double FzCompressionKn,
    double MxKnM, double MyKnM, double MzKnM)
{
    public Reaction ToFoundationReaction() => new()
    {
        Node = Joint, LoadCombination = SourceDefinition.Name, CombinationType = SourceDefinition.Classification,
        Fx = FxKn, Fy = FyKn, Fz = FzCompressionKn, Mx = MxKnM, My = MyKnM, Mz = MzKnM
    };
}

public sealed record EtabsReactionImport(EtabsModelSnapshot Model, DateTimeOffset ReadUtc,
    IReadOnlyList<ImportedEtabsReaction> Reactions);

public sealed class ReadOnlyReactionImporter(IEtabsReactionReader reader)
{
    public EtabsReactionImport Import(string expectedSavedModelPath, IReadOnlyList<string> joints,
        IReadOnlyList<EtabsResultRequest> requestedSources)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(joints);
        ArgumentNullException.ThrowIfNull(requestedSources);
        if (string.IsNullOrWhiteSpace(expectedSavedModelPath) ||
            !Path.IsPathFullyQualified(expectedSavedModelPath) ||
            !string.Equals(Path.GetExtension(expectedSavedModelPath), ".edb", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("An explicit, absolute saved ETABS .edb path is required.");
        if (joints.Count is < 1 or > 100 || joints.Any(string.IsNullOrWhiteSpace) ||
            joints.Distinct(StringComparer.OrdinalIgnoreCase).Count() != joints.Count)
            throw new ArgumentException("Supply 1–100 distinct explicit joint object IDs.");
        if (requestedSources.Count is < 1 or > 30 ||
            requestedSources.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name) ||
                !Enum.IsDefined(s.Kind) ||
                s.Classification is not (LoadCombinationType.Service or LoadCombinationType.Ultimate)) ||
            requestedSources.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != requestedSources.Count)
            throw new ArgumentException("Supply 1–30 distinct, explicitly typed Service/Ultimate result sources.");

        var model = reader.ReadSnapshot();
        if (!model.Locked || string.IsNullOrWhiteSpace(model.ModelPath) ||
            !Path.IsPathFullyQualified(model.ModelPath) ||
            !string.Equals(Path.GetFullPath(model.ModelPath), Path.GetFullPath(expectedSavedModelPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The bound model must be locked, saved and match the requested model.");
        if (!Version.TryParse(model.ProductVersion, out var version) || version.Major != 24)
            throw new NotSupportedException("Only ETABS 24 is in the scoped adapter contract.");

        var (force, length) = model.Units switch
        {
            "kN_m_C" => (1d, 1d), "kN_mm_C" => (1d, .001d), "kN_cm_C" => (1d, .01d),
            "N_m_C" => (.001d, 1d), "N_mm_C" => (.001d, .001d), "N_cm_C" => (.001d, .01d),
            _ => throw new NotSupportedException($"ETABS present units '{model.Units}' are not supported by this adapter.")
        };
        CheckSources(requestedSources);

        var output = new List<ImportedEtabsReaction>();
        foreach (string joint in joints)
        {
            EnsureUnchanged(model);
            var rows = reader.ReadExistingJointReactions(joint);
            foreach (var source in requestedSources)
            {
                var matching = rows.Where(row => string.Equals(row.Source, source.Name, StringComparison.Ordinal)).ToArray();
                if (matching.Length != 1)
                    throw new InvalidOperationException($"'{joint}' / '{source.Name}' requires one concurrent result row; returned {matching.Length}.");
                var row = matching[0];
                if (row.Joint != joint || string.IsNullOrWhiteSpace(row.Element) ||
                    !row.LocalAxesAreGlobal || !row.VerticalDisplacementRestrained ||
                    !(string.IsNullOrWhiteSpace(row.StepType) ||
                        string.Equals(row.StepType, "Single Value", StringComparison.Ordinal)) || row.Step != 0)
                    throw new InvalidOperationException($"Unverified identity/axes, vertical restraint, or result step at '{joint}' / '{source.Name}'.");

                // ETABS reaction acts on the structure. Footing action is its opposite.
                // Internal horizontal/moment axes are global. Fz is positive compression, i.e. downward footing action.
                double[] values = [-row.F1 * force, -row.F2 * force, row.F3 * force,
                    -row.M1 * force * length, -row.M2 * force * length, -row.M3 * force * length];
                if (values.Any(v => !double.IsFinite(v)))
                    throw new InvalidOperationException($"'{joint}' / '{source.Name}' contains nonfinite results.");
                output.Add(new ImportedEtabsReaction(row, source, joint, values[0], values[1], values[2],
                    values[3], values[4], values[5]));
            }
            EnsureUnchanged(model);
        }
        CheckSources(requestedSources);
        EnsureUnchanged(model);
        return new EtabsReactionImport(model, DateTimeOffset.UtcNow, output.AsReadOnly());
    }

    private void CheckSources(IEnumerable<EtabsResultRequest> sources)
    {
        foreach (var source in sources)
            if (!reader.IsFinishedLinearSourceSelected(source))
                throw new InvalidOperationException($"'{source.Name}' is not a finished, supported and already selected result source.");
    }

    private void EnsureUnchanged(EtabsModelSnapshot model)
    {
        if (reader.ReadSnapshot() != model)
            throw new InvalidOperationException("ETABS version, model identity, units or lock state changed during the read.");
    }
}
