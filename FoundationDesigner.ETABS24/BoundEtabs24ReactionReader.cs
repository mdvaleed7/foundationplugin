using ETABSv1;
using FoundationDesigner.ETABS;

namespace FoundationDesigner.ETABS24;

/// <summary>Typed read-only wrapper. Caller retains ownership of the already-bound model and CSI thread.</summary>
public sealed class BoundEtabs24ReactionReader(cSapModel model, string? expectedSavedPath = null) : IEtabsReactionReader
{
    private readonly cSapModel _model = model ?? throw new ArgumentNullException(nameof(model));

    public EtabsModelSnapshot ReadSnapshot()
    {
        string version = "";
        double numeric = 0;
        Require(_model.GetVersion(ref version, ref numeric), "GetVersion");
        return new EtabsModelSnapshot(ResolveSavedPath(), version,
            _model.GetPresentUnits().ToString(), _model.GetModelIsLocked());
    }

    private string ResolveSavedPath()
    {
        string raw=_model.GetModelFilename(true);
        if(expectedSavedPath is null) return raw; // legacy explicitly model-bound reader behavior
        string expected=Path.GetFullPath(expectedSavedPath);
        if(!Path.IsPathFullyQualified(raw))
            throw new InvalidOperationException("ETABS did not return an absolute bound filename.");
        if(string.Equals(Path.GetFullPath(raw),expected,StringComparison.OrdinalIgnoreCase)) return expected;
        // CSI can expose an analysis working .$et sibling. Only accept an exact verified alias.
        string expectedDirectory=Path.GetDirectoryName(expected)!;
        string? currentDirectory=Path.GetDirectoryName(raw);
        if(!string.Equals(Path.GetFullPath(raw),Path.Combine(expectedDirectory,Path.GetFileNameWithoutExtension(expected)+".$et"),StringComparison.OrdinalIgnoreCase)||
            !string.Equals(currentDirectory,expectedDirectory,StringComparison.OrdinalIgnoreCase)||
            !string.Equals(Path.GetFullPath(_model.GetModelFilepath()).TrimEnd(Path.DirectorySeparatorChar),expectedDirectory.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)||
            !string.Equals(_model.GetModelFilename(false),Path.GetFileName(expected),StringComparison.OrdinalIgnoreCase)||
            !File.Exists(expected))
            throw new InvalidOperationException("The running ETABS model is not the explicitly identified saved database.");
        return expected;
    }

    public bool IsFinishedLinearSourceSelected(EtabsResultRequest source)
    {
        bool selected = false;
        switch (source.Kind)
        {
            case EtabsResultKind.LinearStaticCase:
                return _model.Results.Setup.GetCaseSelectedForOutput(source.Name, ref selected) == 0 &&
                    selected && IsFinishedLinearCase(source.Name);
            case EtabsResultKind.LinearAdditiveCombination:
                if (_model.Results.Setup.GetComboSelectedForOutput(source.Name, ref selected) != 0 || !selected)
                    return false;
                int comboType = -1;
                if (_model.RespCombo.GetTypeCombo(source.Name, ref comboType) != 0 || comboType != 0)
                    return false;
                int count = 0;
                eCNameType[] types = [];
                string[] names = [];
                double[] factors = [];
                if (_model.RespCombo.GetCaseList(source.Name, ref count, ref types, ref names, ref factors) != 0 ||
                    count < 1 || !Sized(count, types, names, factors))
                    return false;
                // No nested combos, envelopes, spectrum, staged or multi-step cases in this adapter.
                return Enumerable.Range(0, count).All(i => types[i] == eCNameType.LoadCase &&
                    !string.IsNullOrWhiteSpace(names[i]) && double.IsFinite(factors[i]) &&
                    IsFinishedLinearCase(names[i]));
            default:
                return false;
        }
    }

    public IReadOnlyList<EtabsJointReactionRow> ReadExistingJointReactions(string joint)
    {
        int count = 0;
        string[] objects = [], elements = [], sources = [], stepTypes = [];
        double[] steps = [], f1 = [], f2 = [], f3 = [], m1 = [], m2 = [], m3 = [];
        Require(_model.Results.JointReact(joint, eItemTypeElm.ObjectElm, ref count, ref objects,
            ref elements, ref sources, ref stepTypes, ref steps, ref f1, ref f2, ref f3, ref m1, ref m2, ref m3),
            "Results.JointReact");
        if (count <= 0 || !Sized(count, objects, elements, sources, stepTypes, steps, f1, f2, f3, m1, m2, m3))
            throw new InvalidOperationException($"Missing or malformed ETABS result arrays at '{joint}'.");

        var elementMetadata = new Dictionary<string, (bool Identity, bool FixedZ)>(StringComparer.Ordinal);
        var rows = new List<EtabsJointReactionRow>(count);
        for (int i = 0; i < count; i++)
        {
            string element = elements[i];
            if (string.IsNullOrWhiteSpace(element))
                throw new InvalidOperationException($"No point element ID at '{joint}'.");
            if (!elementMetadata.TryGetValue(element, out var metadata))
            {
                double[] transform = [];
                bool[] restraint = [];
                Require(_model.PointElm.GetTransformationMatrix(element, ref transform), "PointElm.GetTransformationMatrix");
                Require(_model.PointElm.GetRestraint(element, ref restraint), "PointElm.GetRestraint");
                metadata = (IsIdentity(transform), restraint is { Length: 6 } && restraint[2]);
                elementMetadata.Add(element, metadata);
            }
            rows.Add(new EtabsJointReactionRow(objects[i], element, sources[i], stepTypes[i],
                steps[i], f1[i], f2[i], f3[i], m1[i], m2[i], m3[i], metadata.Identity, metadata.FixedZ));
        }
        return rows.AsReadOnly();
    }

    private bool IsFinishedLinearCase(string name)
    {
        eLoadCaseType type = default;
        int subtype = 0;
        if (_model.LoadCases.GetTypeOAPI(name, ref type, ref subtype) != 0 || type != eLoadCaseType.LinearStatic)
            return false;
        int count = 0;
        string[] names = [];
        int[] statuses = [];
        if (_model.Analyze.GetCaseStatus(ref count, ref names, ref statuses) != 0 || !Sized(count, names, statuses))
            return false;
        int[] matches = Enumerable.Range(0, count).Where(i => names[i] == name).ToArray();
        return matches.Length == 1 && statuses[matches[0]] == 4; // CSI "Finished"
    }

    private static bool IsIdentity(double[] transform) => transform is { Length: 9 } &&
        Enumerable.Range(0, 9).All(i => double.IsFinite(transform[i]) &&
            Math.Abs(transform[i] - (i % 4 == 0 ? 1 : 0)) <= 1e-9);

    private static bool Sized(int count, params Array[] arrays) =>
        count >= 0 && arrays.All(a => a is not null && a.Length == count);

    private static void Require(int result, string call)
    {
        if (result != 0)
            throw new InvalidOperationException($"ETABS {call} returned status {result}; no import was produced.");
    }
}
