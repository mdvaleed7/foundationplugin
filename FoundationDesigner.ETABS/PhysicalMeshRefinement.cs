using FoundationDesigner.Core.Meshing;
namespace FoundationDesigner.ETABS;
/// <summary>General bounded local tensor refinement for an already reviewed rectangular native raft definition.</summary>
public static class PhysicalMeshRefinement
{
    public sealed record Request(IReadOnlyList<double> ProtectedX,IReadOnlyList<double> ProtectedY,
        IReadOnlyList<ConformingTensorMesh.Band> RefineX,IReadOnlyList<ConformingTensorMesh.Band> RefineY,
        double MinimumIntervalM,double MaximumAspectRatio,int MaximumCells=4096);
    public sealed record Report(int BaselinePanels,int PlannedPanels,double MinimumIntervalM,double MaximumAspectRatio,
        IReadOnlyList<double> X,IReadOnlyList<double> Y,string Status);
    public static (MultiRaftHandoff.MeshStations Stations,Report Summary) Prepare(MultiRaftHandoff.Plan baseline,Request q)
    {
        ArgumentNullException.ThrowIfNull(baseline);ArgumentNullException.ThrowIfNull(q);
        var x=baseline.Nodes.Select(n=>n.X).Distinct().Order().ToArray();
        var y=baseline.Nodes.Select(n=>n.Y).Distinct().Order().ToArray();
        var g=baseline.Request.Geometry;
        if((long)(x.Length-1)*(y.Length-1)!=baseline.Panels.Count||baseline.Nodes.Count!=(long)x.Length*y.Length||
            baseline.Nodes.Any(n=>n.Z!=g.ShellZ)||q.ProtectedX is null||q.ProtectedY is null)
            throw new ArgumentException("Only the reviewed full rectangular planar raft mesh is eligible.");
        // Treat every inherited baseline station as protected. No moving or deleting geometry or prior mesh nodes.
        var m=ConformingTensorMesh.Create(new([new("RAFT",x[0],x[^1],y[0],y[^1])],
            x.Concat(q.ProtectedX).Distinct().ToArray(),y.Concat(q.ProtectedY).Distinct().ToArray(),
            q.RefineX,q.RefineY,[],g.TargetPanel,q.MinimumIntervalM,q.MaximumAspectRatio,q.MaximumCells));
        if(m.Cells.Count<=baseline.Panels.Count)
            throw new ArgumentException("Request did not refine the reviewed baseline.");
        if(!x.All(m.U.Contains)||!y.All(m.V.Contains)||m.TensorCellCount!=m.Cells.Count)
            throw new ArgumentException("Baseline station or solid panel lost.");
        return (new(m.U,m.V,true),new(baseline.Panels.Count,m.Cells.Count,m.MinimumIntervalM,m.LargestAspectRatio,m.U,m.V,
            "PREVIEW_ONLY_REQUIRES_NATIVE_MESH_AND_RESULT_VALIDATION"));
    }
}
