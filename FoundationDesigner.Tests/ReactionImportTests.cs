using FoundationDesigner.Core.Models;
using FoundationDesigner.ETABS;

namespace FoundationDesigner.Tests;

public sealed class ReactionImportTests
{
    private static readonly string ModelPath = Path.Combine(Path.GetTempPath(), "Synthetic-FDN.edb");
    private static readonly EtabsResultRequest Service = new("Operating", EtabsResultKind.LinearStaticCase, LoadCombinationType.Service);
    private static readonly EtabsResultRequest Ultimate = new("ULS-01", EtabsResultKind.LinearAdditiveCombination, LoadCombinationType.Ultimate);
    private static readonly EtabsJointReactionRow Raw =
        new("J1", "E1", "Operating", "", 0, 12000, -4000, 600000, -25000000, 8000000, 1000000, true, true);

    private sealed class FakeReader : IEtabsReactionReader
    {
        public EtabsModelSnapshot Snapshot { get; set; } = new(ModelPath, "24.0.0", "N_mm_C", true);
        public List<EtabsJointReactionRow> Rows { get; set; } = [Raw, Raw with { Source = "ULS-01", F3 = 900000 }];
        public bool Selected { get; set; } = true;
        public bool ChangeAfterRead { get; set; }
        public int Reads { get; private set; }
        public EtabsModelSnapshot ReadSnapshot() =>
            ChangeAfterRead && Reads > 0 ? Snapshot with { Units = "kN_m_C" } : Snapshot;
        public bool IsFinishedLinearSourceSelected(EtabsResultRequest source) => Selected &&
            source.Name is "Operating" or "ULS-01";
        public IReadOnlyList<EtabsJointReactionRow> ReadExistingJointReactions(string joint)
        {
            Reads++;
            return Rows;
        }
    }

    [Fact]
    public void PreservesConcurrentRowsExplicitTypesProvenanceAndConvertsActions()
    {
        var reader = new FakeReader();
        var imported = new ReadOnlyReactionImporter(reader).Import(ModelPath, ["J1"], [Service, Ultimate]);
        Assert.Equal(reader.Snapshot, imported.Model);
        Assert.Equal(1, reader.Reads);
        Assert.Collection(imported.Reactions, service =>
        {
            Assert.Equal(Raw, service.SourceRow);
            Assert.Equal(Service, service.SourceDefinition);
            var r = service.ToFoundationReaction();
            Assert.Equal(LoadCombinationType.Service, r.CombinationType);
            Assert.Equal(-12, r.Fx, 10);
            Assert.Equal(4, r.Fy, 10);
            Assert.Equal(600, r.Fz, 10);
            Assert.Equal(25, r.Mx, 10);
            Assert.Equal(-8, r.My, 10);
            Assert.Equal(-1, r.Mz, 10);
            // Centered 3 x 2 support footprint: 600/6 = 100 kPa before overturning.
            Assert.Equal(100, r.Fz / (3 * 2), 10);
        }, ultimate =>
        {
            Assert.Equal(LoadCombinationType.Ultimate, ultimate.ToFoundationReaction().CombinationType);
            Assert.Equal(900, ultimate.FzCompressionKn, 10);
        });
    }

    [Fact]
    public void UpwardFootingActionRemainsUplift()
    {
        var reader = new FakeReader { Rows = [Raw with { F3 = -600000, StepType = "Single Value" }] };
        var imported = new ReadOnlyReactionImporter(reader).Import(ModelPath, ["J1"], [Service]);
        Assert.Equal(-600, Assert.Single(imported.Reactions).ToFoundationReaction().Fz, 10);
    }

    [Theory]
    [InlineData("rotated")]
    [InlineData("restraint")]
    [InlineData("envelope")]
    [InlineData("nonzero-step")]
    [InlineData("single-with-step")]
    [InlineData("nonfinite")]
    [InlineData("wrong-object")]
    [InlineData("no result")]
    [InlineData("duplicate row")]
    [InlineData("unselected")]
    [InlineData("model changes")]
    [InlineData("wrong model")]
    [InlineData("unlocked")]
    public void MissingOrAmbiguousRuntimeEvidenceRejectsEntireImport(string scenario)
    {
        var f = new FakeReader();
        switch (scenario)
        {
            case "rotated": f.Rows[0] = Raw with { LocalAxesAreGlobal = false }; break;
            case "restraint": f.Rows[0] = Raw with { VerticalDisplacementRestrained = false }; break;
            case "envelope": f.Rows[0] = Raw with { StepType = "Max" }; break;
            case "nonzero-step": f.Rows[0] = Raw with { Step = 5 }; break;
            case "single-with-step": f.Rows[0] = Raw with { StepType = "Single Value", Step = 5 }; break;
            case "nonfinite": f.Rows[0] = Raw with { M2 = double.NaN }; break;
            case "wrong-object": f.Rows[0] = Raw with { Joint = "J9" }; break;
            case "no result": f.Rows.Clear(); break;
            case "duplicate row": f.Rows.Add(Raw); break;
            case "unselected": f.Selected = false; break;
            case "model changes": f.ChangeAfterRead = true; break;
            case "wrong model": f.Snapshot = f.Snapshot with { ModelPath = Path.Combine(Path.GetTempPath(), "Other.edb") }; break;
            case "unlocked": f.Snapshot = f.Snapshot with { Locked = false }; break;
        }
        Assert.Throws<InvalidOperationException>(() => new ReadOnlyReactionImporter(f).Import(ModelPath, ["J1"], [Service]));
    }

    [Theory]
    [InlineData("23.1.0", "kN_m_C")]
    [InlineData("24.0.0", "kip_ft_F")]
    public void UnvalidatedVersionOrUnitsRejectBeforeReading(string version, string units)
    {
        var f = new FakeReader { Snapshot = new(ModelPath, version, units, true) };
        Assert.Throws<NotSupportedException>(() => new ReadOnlyReactionImporter(f).Import(ModelPath, ["J1"], [Service]));
        Assert.Equal(0, f.Reads);
    }

    [Fact]
    public void ClassificationCannotBeGuessedFromSourceName()
    {
        var f = new FakeReader();
        Assert.Throws<ArgumentException>(() => new ReadOnlyReactionImporter(f).Import(ModelPath, ["J1"],
            [Ultimate with { Classification = LoadCombinationType.Unknown }]));
        Assert.Equal(0, f.Reads);
    }
}
