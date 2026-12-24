namespace FoundationDesigner.ETABS;

/// <summary>Single-mesh equilibrium benchmark for exact grid-line cuts using element joint forces, not extrapolated shell stresses.
/// CSI element joint forces act on the element and subtract apportioned element loads. Positive F3 is global upward here only
/// after explicit identity joint-axis readback. Boundary tributary spring reaction is removed from recovered traction.
/// No sectional design result is inferred.</summary>
public static class NativeMeshAlignedCut
{
    public record Node(string Id,double X,double Y,double CompressionKpa,double ReactionZKn);
    public record Corner(string Node,double F3Kn);
    public record Cell(string Id,double DownwardKpa,IReadOnlyList<Corner> Corners);
    public record Result(string Status,double? RecoveredKn,double? IndependentKn,double? ResidualKn,double? ToleranceKn,string Reason);
    static bool Finite(params double[] a)=>a.All(double.IsFinite);
    static bool Near(double a,double b)=>Finite(a,b)&&Math.Abs(a-b)<=1e-8;
    public static Result Integrate(MultiRaftShear.Cut cut,IReadOnlyList<Node> nodes,IReadOnlyList<Cell> cells,IReadOnlyList<NativeShellCut.PointApplied> points)
    {
        Result NC(string why)=>new("NOT_CHECKED",null,null,null,null,why);
        if(!cut.GeometryEligible||cut.Axis is not ("X" or "Y")||nodes is null||cells is null||points is null||nodes.Count==0||cells.Count==0||
            nodes.Any(n=>n is null||!Finite(n.X,n.Y,n.CompressionKpa,n.ReactionZKn)||n.CompressionKpa<0)||
            nodes.Select(n=>n.Id).Distinct().Count()!=nodes.Count||nodes.Select(n=>(n.X,n.Y)).Distinct().Count()!=nodes.Count||
            cells.Select(c=>c.Id).Distinct().Count()!=cells.Count||points.Any(p=>p is null||!Finite(p.X,p.Y,p.DownKn))||
            points.Select(p=>(p.X,p.Y)).Distinct().Count()!=points.Count)return NC("Invalid or duplicate exact mesh evidence.");
        var map=nodes.ToDictionary(n=>n.Id);bool x=cut.Axis=="X";double station=x?cut.X0:cut.Y0,start=x?cut.Y0:cut.X0,end=x?cut.Y1:cut.X1;
        double U(Node n)=>x?n.X:n.Y;double V(Node n)=>x?n.Y:n.X;
        if(!Finite(station,start,end)||!Near(start,nodes.Min(V))||!Near(end,nodes.Max(V))||!Near(end-start,cut.WidthM)||
            station<=nodes.Min(U)||station>=nodes.Max(U)||!nodes.Any(n=>Near(U(n),station)))return NC("Cut not exactly inside mesh and full-width.");
        var tributary=nodes.ToDictionary(n=>n.Id,_=>0d);var selectedTrib=nodes.ToDictionary(n=>n.Id,_=>0d);
        var nodal=nodes.ToDictionary(n=>n.Id,_=>0d);var selectedEdge=nodes.ToDictionary(n=>n.Id,_=>0d);
        double area=0,negativeArea=0,down=0,soil=0;
        foreach(var c in cells)
        {
            if(c is null||!double.IsFinite(c.DownwardKpa)||c.Corners is not {Count:4}||c.Corners.Select(q=>q.Node).Distinct().Count()!=4||
                c.Corners.Any(q=>!map.ContainsKey(q.Node)||!double.IsFinite(q.F3Kn)))return NC("Malformed element joint forces.");
            var ns=c.Corners.Select(q=>map[q.Node]).ToArray();
            double x0=ns.Min(q=>q.X),x1=ns.Max(q=>q.X),y0=ns.Min(q=>q.Y),y1=ns.Max(q=>q.Y);
            if(x1<=x0||y1<=y0||ns.Select(q=>q.X).Distinct().Count()!=2||ns.Select(q=>q.Y).Distinct().Count()!=2)return NC("Nonrectangular shell cell.");
            double a=(x1-x0)*(y1-y0),lo=ns.Min(U),hi=ns.Max(U);
            if(lo<station-1e-8&&hi>station+1e-8)return NC("Cut crosses an element interior; mesh alignment required.");
            bool selected=hi<=station+1e-8;area+=a;
            if(selected){negativeArea+=a;down+=a*c.DownwardKpa;soil+=a*ns.Average(q=>q.CompressionKpa);}
            foreach(var q in c.Corners)
            {
                tributary[q.Node]+=a/4;nodal[q.Node]+=q.F3Kn;
                if(selected){selectedTrib[q.Node]+=a/4;if(Near(U(map[q.Node]),station))selectedEdge[q.Node]+=q.F3Kn;}
            }
        }
        if(!Near(area,(nodes.Max(n=>n.X)-nodes.Min(n=>n.X))*(nodes.Max(n=>n.Y)-nodes.Min(n=>n.Y)))||
            !Near(negativeArea,(station-nodes.Min(U))*(end-start)))return NC("Incomplete area or side free body.");
        var appliedPoints=nodes.ToDictionary(n=>n.Id,_=>0d);
        foreach(var p in points)
        {
            var matches=nodes.Where(n=>Near(n.X,p.X)&&Near(n.Y,p.Y)).ToArray();
            if(matches.Length!=1||Near(U(matches[0]),station))return NC("Applied point must be at one exact mesh node away from cut.");
            appliedPoints[matches[0].Id]-=p.DownKn;
            if(U(matches[0])<station)down+=p.DownKn;
        }
        // Independent assembled joint balance: sum element-end F3 equals spring/support reaction plus direct joint action.
        foreach(var n in nodes)
        {
            double expected=n.ReactionZKn+appliedPoints[n.Id];
            if(tributary[n.Id]<=0||Math.Abs(nodal[n.Id]-expected)>Math.Max(.01,.001*Math.Abs(expected))||
                Math.Abs(n.ReactionZKn-tributary[n.Id]*n.CompressionKpa)>Math.Max(.01,.001*Math.Abs(n.ReactionZKn)))
                return NC("Joint force assembly or tributary soil reaction does not agree with independent readback.");
        }
        double recovered=nodes.Where(n=>Near(U(n),station)).Sum(n=>selectedEdge[n.Id]-n.ReactionZKn*selectedTrib[n.Id]/tributary[n.Id]);
        double independent=down-soil,res=recovered-independent,tol=Math.Max(.01,.01*Math.Abs(independent));
        return new(Math.Abs(res)<=tol?"MESH_ALIGNED_EQUILIBRIUM_WITHIN":"NOT_CHECKED_EQUILIBRIUM",recovered,independent,res,tol,
            "Single mesh exact section-line recovery; does not establish mesh convergence, local code shear or whole raft design.");
    }
}
