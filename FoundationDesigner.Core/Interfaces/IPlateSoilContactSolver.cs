namespace FoundationDesigner.Core.Interfaces;

/// <summary>
/// Future verification boundary, not a solver. A provider must independently validate its mesh,
/// constitutive/contact model, equilibrium and benchmark envelope before any design use.
/// </summary>
public interface IPlateSoilContactSolver
{
    PlateSoilContactResult Solve(PlateSoilContactInput input);
}

public readonly record struct PlateNode(double XMetres, double YMetres);
public readonly record struct PlateQuad(int A, int B, int C, int D);
public readonly record struct PlateNodalLoad(int Node, double DownwardKn, double MxKnM, double MyKnM);
public sealed record PlateSoilContactInput(IReadOnlyList<PlateNode> Nodes, IReadOnlyList<PlateQuad> Elements,
    IReadOnlyList<PlateNodalLoad> Loads, double ThicknessMetres, double ElasticModulusKpa,
    double PoissonsRatio, double VerticalSubgradeModulusKnPerM3);
public sealed record PlateSoilContactResult(bool Converged, string VerificationBasis,
    IReadOnlyList<double> DownwardDisplacementsMetres, IReadOnlyList<double> UpwardSoilPressureKpa,
    double VerticalResidualKn, double MomentXResidualKnM, double MomentYResidualKnM);
