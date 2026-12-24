namespace FoundationDesigner.ETABS;

/// <summary>Offline signed shell resultant quadrature for a verified axis-aligned rectangular mesh.</summary>
public static class NativeShellCut
{
    public record Corner(double X,double Y,double V13,double V23,double SoilUpKpa);
    public record Cell(string Id,double AppliedDownKpa,IReadOnlyList<Corner> Corners);
    public record PointApplied(string Id,double X,double Y,double DownKn);
    public record Observation(string CutId,string Status,double? SignedShellKn,double? FreeBodyKn,double? ResidualKn,double? ToleranceKn,
        IReadOnlyList<MultiRaftShear.Segment> Segments,string Reason);
    private record Rect(Cell Cell,double X0,double X1,double Y0,double Y1,Corner LL,Corner LR,Corner UR,Corner UL);
    static bool Finite(params double[] a)=>a.All(double.IsFinite);
    static bool Near(double a,double b)=>Math.Abs(a-b)<=1e-9;
    static Rect Rectify(Cell c)
    {
        if(c is null||c.Corners is null||c.Corners.Count!=4||!double.IsFinite(c.AppliedDownKpa)||
            c.Corners.Any(a=>a is null||!Finite(a.X,a.Y,a.V13,a.V23,a.SoilUpKpa)||a.SoilUpKpa<0))
            throw new ArgumentException("Malformed element or tensile soil pressure.");
        double x0=c.Corners.Min(a=>a.X),x1=c.Corners.Max(a=>a.X),y0=c.Corners.Min(a=>a.Y),y1=c.Corners.Max(a=>a.Y);
        if(x1-x0<=1e-9||y1-y0<=1e-9)throw new ArgumentException("Degenerate element.");
        Corner At(double x,double y)=>c.Corners.Single(a=>Near(a.X,x)&&Near(a.Y,y));
        return new(c,x0,x1,y0,y1,At(x0,y0),At(x1,y0),At(x1,y1),At(x0,y1));
    }
    static double Interp(Rect r,double x,double y,Func<Corner,double> f)
    {
        double u=(x-r.X0)/(r.X1-r.X0),v=(y-r.Y0)/(r.Y1-r.Y0);
        return (1-u)*(1-v)*f(r.LL)+u*(1-v)*f(r.LR)+u*v*f(r.UR)+(1-u)*v*f(r.UL);
    }
    public static Observation Integrate(MultiRaftShear.Cut cut,IReadOnlyList<Cell> cells,IReadOnlyList<PointApplied>? points=null)
    {
        Observation NC(string reason)=>new(cut.Id,"NOT_CHECKED",null,null,null,null,[],reason);
        if(!cut.GeometryEligible||cut.Axis is not ("X" or "Y")||cells is null||cells.Count==0||
            cells.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=cells.Count)return NC("Unsupported geometry or element roster.");
        Rect[] rr=cells.Select(Rectify).ToArray();bool alongX=cut.Axis=="X";
        var xs=rr.SelectMany(r=>new[]{r.X0,r.X1}).Distinct().Order().ToArray();
        var ys=rr.SelectMany(r=>new[]{r.Y0,r.Y1}).Distinct().Order().ToArray();
        if((long)(xs.Length-1)*(ys.Length-1)!=rr.Length||
            rr.Select(r=>(r.X0,r.Y0)).Distinct().Count()!=rr.Length||
            rr.Any(r=>Array.IndexOf(xs,r.X1)!=Array.IndexOf(xs,r.X0)+1||Array.IndexOf(ys,r.Y1)!=Array.IndexOf(ys,r.Y0)+1))
            return NC("Mesh is not one complete nonoverlapping conforming rectangular grid.");
        // Section normal points toward positive global X/Y throughout: integrate negative-side free body.
        double station=alongX?cut.X0:cut.Y0,start=alongX?cut.Y0:cut.X0,end=alongX?cut.Y1:cut.X1;
        if(!Finite(station,start,end)||end<=start||!Near(end-start,cut.WidthM)||
            !Near(alongX?cut.X1:cut.Y1,station))return NC("Cut must be the explicit full-width orthogonal line.");
        double Lo(Rect r)=>alongX?r.X0:r.Y0;double Hi(Rect r)=>alongX?r.X1:r.Y1;
        double SLo(Rect r)=>alongX?r.Y0:r.X0;double SHi(Rect r)=>alongX?r.Y1:r.X1;
        if(!Near(start,rr.Min(SLo))||!Near(end,rr.Max(SHi)))return NC("Cut does not span raft.");
        // Deliberately do not choose or average the two values at a mesh-face discontinuity.
        // A later one-sided cut/boundary recovery needs its own verified convention.
        if(rr.Any(r=>Near(station,Lo(r))||Near(station,Hi(r))))return NC("Cut coincides with a mesh boundary; one-sided result recovery not qualified.");
        var cross=rr.Where(r=>Lo(r)<station&&Hi(r)>station).OrderBy(SLo).ToArray();
        var seg=new List<MultiRaftShear.Segment>();double at=start,shell=0;
        foreach(var r in cross)
        {
            if(!Near(SLo(r),at))return NC("Cut element gap/overlap.");
            double q0=alongX?Interp(r,station,r.Y0,z=>z.V13):Interp(r,r.X0,station,z=>z.V23);
            double q1=alongX?Interp(r,station,r.Y1,z=>z.V13):Interp(r,r.X1,station,z=>z.V23);
            double len=SHi(r)-SLo(r);shell+=len*(q0+q1)/2;
            seg.Add(new(SLo(r)-start,SHi(r)-start,q0,q1));at=SHi(r);
        }
        if(!Near(at,end)||seg.Count==0)return NC("Incomplete cut line.");
        // Independently integrate uniform applied pressure and bilinear nodal soil pressure
        // over the negative-coordinate free body. For bilinear quadrature on clipped
        // axis-aligned rectangles, four-corner mean times area is exact for the interpolant.
        double applied=0,soil=0,area=0;
        foreach(var r in rr)
        {
            double x1=alongX?Math.Min(r.X1,station):r.X1,y1=alongX?r.Y1:Math.Min(r.Y1,station);
            if(x1<=r.X0||y1<=r.Y0)continue;
            double a=(x1-r.X0)*(y1-r.Y0);
            double q=(Interp(r,r.X0,r.Y0,z=>z.SoilUpKpa)+Interp(r,x1,r.Y0,z=>z.SoilUpKpa)+
                Interp(r,x1,y1,z=>z.SoilUpKpa)+Interp(r,r.X0,y1,z=>z.SoilUpKpa))/4;
            applied+=a*r.Cell.AppliedDownKpa;soil+=a*q;area+=a;
        }
                if(points is not null)
        {
            if(points.Any(p=>p is null||!Finite(p.X,p.Y,p.DownKn)||string.IsNullOrWhiteSpace(p.Id))||
                points.Select(p=>p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=points.Count||
                points.Select(p=>(p.X,p.Y)).Distinct().Count()!=points.Count)return NC("Malformed/duplicate applied point force.");
            foreach(var p in points)
            {
                double u=alongX?p.X:p.Y,v=alongX?p.Y:p.X;
                if(u<rr.Min(Lo)||u>rr.Max(Hi)||v<start||v>end||Near(u,station))return NC("Point force outside raft or on ambiguous cut.");
                if(u<station)applied+=p.DownKn;
            }
        }
        double expectedArea=(station-rr.Min(Lo))*(end-start);
        if(!Near(area,expectedArea)||!Finite(shell,applied,soil))return NC("Free-body mesh area or arithmetic mismatch.");
        double free=applied-soil,res=shell-free,tol=Math.Max(.01,.01*Math.Abs(free));
        return new(cut.Id,Math.Abs(res)<=tol?"SINGLE_MESH_EQUILIBRIUM_WITHIN":"NOT_CHECKED_EQUILIBRIUM",shell,free,res,tol,seg,
            "Signed negative-side free-body check; one mesh only. No convergence, sectional capacity, punching or whole-raft PASS inferred.");
    }
}
