namespace FoundationDesigner.Core.Meshing;

/// <summary>
/// Bounded, deterministic conforming tensor mesh for axis-aligned rectangles in a reviewed local plane.
/// Tiles must explicitly partition the bounding rectangle; Void tiles model openings. No CSI calls or design credit.
/// Local bands split existing intervals along whole grid lines (not quadtree patches).
/// </summary>
public static class ConformingTensorMesh
{
    public sealed record Tile(string Id,double U0,double U1,double V0,double V1,bool Void=false);
    public sealed record Band(double FromM,double ToM,double MaximumM);
    public sealed record Anchor(string SourceJoint,double U,double V);
    public sealed record Request(IReadOnlyList<Tile> Tiles,IReadOnlyList<double> ProtectedU,IReadOnlyList<double> ProtectedV,
        IReadOnlyList<Band> RefineU,IReadOnlyList<Band> RefineV,IReadOnlyList<Anchor> Anchors,
        double TargetM,double MinimumM,double MaximumAspectRatio,int MaximumCells=4096);
    public readonly record struct Node(int I,int J,double U,double V,string? SourceJoint);
    public sealed record Cell(int I,int J,string RegionId,Node[] Corners,double AreaM2,double AspectRatio);
    public sealed record Plan(IReadOnlyList<double> U,IReadOnlyList<double> V,IReadOnlyList<Cell> Cells,
        IReadOnlyDictionary<string,double> AreaByRegion,double SolidAreaM2,double VoidAreaM2,double MinimumIntervalM,
        double LargestAspectRatio,int TensorCellCount,string Status);
    private static bool Finite(double x)=>double.IsFinite(x);
    private static void Need(bool q,string why){if(!q)throw new ArgumentException(why);}
    private static bool Near(double a,double b)=>Math.Abs(a-b)<=1e-9*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));

    public static Plan Create(Request r)
    {
        ArgumentNullException.ThrowIfNull(r);
        Need(r.Tiles is {Count:>0 and <=256}&&r.ProtectedU is {Count:<=100}&&r.ProtectedV is {Count:<=100}&&
            r.RefineU is {Count:<=40}&&r.RefineV is {Count:<=40}&&r.Anchors is {Count:<=4096},"Invalid bounded mesh request.");
        Need(Finite(r.TargetM)&&Finite(r.MinimumM)&&r.TargetM>=r.MinimumM&&r.MinimumM>0&&
            Finite(r.MaximumAspectRatio)&&r.MaximumAspectRatio>=1&&r.MaximumCells is >=1 and <=4096,
            "Require positive length/quality bounds and 1-4096 cells.");
        Need(r.Tiles.All(t=>t is not null&&!string.IsNullOrWhiteSpace(t.Id)&&Finite(t.U0)&&Finite(t.U1)&&Finite(t.V0)&&Finite(t.V1)&&
            t.U1>t.U0&&t.V1>t.V0)&&r.Tiles.Any(t=>!t.Void),"Invalid or entirely void tile partition.");
        // A region may consist of multiple explicit rectangular tiles; it cannot be both solid and void.
        Need(r.Tiles.GroupBy(t=>t.Id,StringComparer.Ordinal).All(g=>g.Select(t=>t.Void).Distinct().Count()==1),"Mixed solid/void region identity.");
        var u0=r.Tiles.Min(t=>t.U0);var u1=r.Tiles.Max(t=>t.U1);var v0=r.Tiles.Min(t=>t.V0);var v1=r.Tiles.Max(t=>t.V1);
        Need(r.Anchors.All(a=>a is not null&&!string.IsNullOrWhiteSpace(a.SourceJoint)&&Finite(a.U)&&Finite(a.V)&&
            r.Tiles.Any(t=>!t.Void&&a.U>=t.U0&&a.U<=t.U1&&a.V>=t.V0&&a.V<=t.V1)),"Source anchor outside solid domain.");
        Need(r.Anchors.Select(a=>a.SourceJoint).Distinct(StringComparer.Ordinal).Count()==r.Anchors.Count&&
            r.Anchors.Select(a=>(a.U,a.V)).Distinct().Count()==r.Anchors.Count,"Ambiguous/coincident source joint identity; do not merge.");
        var u=Axis(u0,u1,r.TargetM,r.MinimumM,r.ProtectedU.Concat(r.Tiles.SelectMany(t=>new[]{t.U0,t.U1})).Concat(r.Anchors.Select(a=>a.U)),r.RefineU);
        var v=Axis(v0,v1,r.TargetM,r.MinimumM,r.ProtectedV.Concat(r.Tiles.SelectMany(t=>new[]{t.V0,t.V1})).Concat(r.Anchors.Select(a=>a.V)),r.RefineV);
        long total=(long)(u.Length-1)*(v.Length-1);
        Need(total<=r.MaximumCells,"Tensor grid exceeds cap before allocation; choose reviewed larger target or narrower bands.");
        var anchors=r.Anchors.ToDictionary(a=>(a.U,a.V),a=>a.SourceJoint);
        Node N(int i,int j)=>new(i,j,u[i],v[j],anchors.GetValueOrDefault((u[i],v[j])));
        var cells=new List<Cell>();var areas=new Dictionary<string,double>(StringComparer.Ordinal);double voidArea=0,maxAspect=0;
        for(int i=0;i<u.Length-1;i++) for(int j=0;j<v.Length-1;j++)
        {
            // Exact control lines guarantee entire cell belongs to one tile; no centroid-only inference.
            var matching=r.Tiles.Where(t=>u[i]>=t.U0&&u[i+1]<=t.U1&&v[j]>=t.V0&&v[j+1]<=t.V1).ToArray();
            Need(matching.Length==1,"Unpartitioned gap or overlapping tiles. Explicitly represent voids.");
            var tile=matching[0];double du=u[i+1]-u[i],dv=v[j+1]-v[j],area=du*dv;
            Need(Finite(area)&&area>0,"Degenerate or non-finite cell.");
            if(tile.Void){voidArea+=area;continue;}
            double aspect=Math.Max(du/dv,dv/du);
            Need(Finite(aspect)&&aspect<=r.MaximumAspectRatio+1e-9,"Unqualified solid cell aspect ratio; change targets, not protected geometry.");
            maxAspect=Math.Max(maxAspect,aspect);areas[tile.Id]=areas.GetValueOrDefault(tile.Id)+area;
            cells.Add(new(i,j,tile.Id,[N(i,j),N(i+1,j),N(i+1,j+1),N(i,j+1)],area,aspect));
        }
        foreach(var g in r.Tiles.Where(t=>!t.Void).GroupBy(t=>t.Id,StringComparer.Ordinal))
            Need(Near(areas.GetValueOrDefault(g.Key),g.Sum(t=>(t.U1-t.U0)*(t.V1-t.V0))),"Region area not conserved.");
        Need(Near(voidArea,r.Tiles.Where(t=>t.Void).Sum(t=>(t.U1-t.U0)*(t.V1-t.V0)))&&
            Near(areas.Values.Sum()+voidArea,(u1-u0)*(v1-v0)),"Partition area not conserved.");
        // Reject point-only connections between solid pieces (a tensor name would otherwise weld them).
        var occupied=cells.Select(c=>(c.I,c.J)).ToHashSet();
        for(int i=1;i<u.Length-1;i++)for(int j=1;j<v.Length-1;j++){
            bool a=occupied.Contains((i-1,j-1)),b=occupied.Contains((i,j-1)),c=occupied.Contains((i,j)),d=occupied.Contains((i-1,j));
            Need(!((a&&c&&!b&&!d)||(b&&d&&!a&&!c)),"Point-only connection requires explicit topology review.");
        }
        Need(anchors.All(a=>cells.Any(c=>c.Corners.Any(n=>n.SourceJoint==a.Value))),"Unreferenced solid anchor.");
        return new(Array.AsReadOnly(u),Array.AsReadOnly(v),cells.AsReadOnly(),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string,double>(areas),areas.Values.Sum(),voidArea,
            Math.Min(u.Zip(u.Skip(1),(a,b)=>b-a).Min(),v.Zip(v.Skip(1),(a,b)=>b-a).Min()),maxAspect,(int)total,
            "PREVIEW_ONLY_NATIVE_CONNECTIVITY_AND_CONVERGENCE_NOT_CHECKED");
    }

    private static double[] Axis(double low,double high,double target,double min,IEnumerable<double> protectedLines,IReadOnlyList<Band> bands)
    {
        Need(bands.All(b=>b is not null&&Finite(b.FromM)&&Finite(b.ToM)&&Finite(b.MaximumM)&&b.FromM>=low&&b.ToM<=high&&
            b.ToM>b.FromM&&b.MaximumM>=min),"Invalid refinement band.");
        var controls=protectedLines.Concat(bands.SelectMany(b=>new[]{b.FromM,b.ToM})).Append(low).Append(high).Distinct().Order().ToArray();
        Need(controls.Length<=100&&controls.All(x=>Finite(x)&&x>=low&&x<=high),"Invalid protected mesh stations.");
        var result=new List<double>{controls[0]};
        for(int i=1;i<controls.Length;i++){
            double a=controls[i-1],b=controls[i],gap=b-a;
            double max=bands.Where(w=>a>=w.FromM&&b<=w.ToM).Select(w=>w.MaximumM).Append(target).Min();
            Need(Finite(gap)&&gap>=min-1e-12,"Near-coincident protected lines create a sliver; no automatic relocation.");
            double count=Math.Ceiling(gap/max-1e-12); // bounded before cast
            Need(Finite(count)&&count>=1&&count<=99&&result.Count+count<=100,"Mesh axis exceeds 100 station limit.");
            var n=(int)count;
            Need(gap/n>=min-1e-12,"Target and minimum spacing incompatible with protected stations.");
            for(int k=1;k<n;k++)result.Add(a+gap*k/n);
            result.Add(b); // retain exact control coordinate, no rounding
        }
        Need(result.Zip(result.Skip(1),(a,b)=>b-a).All(g=>g>0&&g>=min-1e-12),"Numerical degeneracy in refined axis.");
        return result.ToArray();
    }
}
