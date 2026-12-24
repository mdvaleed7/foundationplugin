namespace FoundationDesigner.ETABS;

/// <summary>Staged local finite-cut diagnostic. Requires independently extracted complete typed native results
/// in a common finished ULS step; not a replacement for native provenance, actual developed reinforcement,
/// governing full-width sections, or qualification of four native meshes.</summary>
public static class ActualLocalNativeDemand
{
    public sealed record Node(string Id,double X,double Y,double Z,double UzM,double ReactionUpKn);
    public sealed record Corner(string NodeId,double ShellJointForceUpKn,double SoilPressureUpKpa);
    public sealed record Element(string Id,string ParentId,IReadOnlyList<Corner> Corners);
    public sealed record Evidence(string SavedFdbSha256,string NativeCase,string StepType,double Step, string Units,
        IReadOnlyList<Node> Nodes,IReadOnlyList<Element> Elements);
    public sealed record Report(string Family,string Level,string FdbHash,string Case,double? MainUpKn,double? LowerUpKn,double? UpperUpKn,
        double AppliedDownKn,double SoilUpKn,double GlobalReactionUpKn,double GlobalIntegratedPressureUpKn,double MaxNodalResidualKn,
        string Status,string DesignStatus);
    public sealed record PairReport(string Status,double CoarseClosureKn,double FineClosureKn,double MainMeshChangeKn,double LowerMeshChangeKn,double UpperMeshChangeKn,string DesignStatus);
    // Cross-family closure is deliberately only a diagnostic candidate: no acceptance of capacity, actual reinforcement, or generalized solver fidelity.
    public static PairReport Compare(IReadOnlyList<Report> reports)
    {
        Need(reports.Count==4&&reports.Select(r=>r.FdbHash).Distinct().Count()==4&&reports.Select(r=>r.Case).Distinct().Count()==1&&reports.All(r=>r.Status=="STAGED_SINGLE_NATIVE_WITNESS_CROSS_FAMILY_NOT_CHECKED"),"Require distinct same-case archived witness roster.");
        Report Get(string f,string l)=>reports.Single(r=>r.Family==f&&r.Level==l);
        double Required(double? v)=>v is double a&&double.IsFinite(a)?a:throw new ArgumentException("Missing signed component.");
        var xc=Get("XMain","Coarse");var xf=Get("XMain","Fine");var yc=Get("YSide","Coarse");var yf=Get("YSide","Fine");
        Need(reports.All(r=>Near(r.AppliedDownKn,xc.AppliedDownKn,1e-6)),"Independent applied force changed across mesh families.");
        double Closure(Report a,Report b){double native=Required(a.MainUpKn)+Required(b.LowerUpKn)+Required(b.UpperUpKn);return Math.Max(Math.Abs(native-a.AppliedDownKn+a.SoilUpKn),Math.Abs(native-b.AppliedDownKn+b.SoilUpKn));}
        double main=Math.Abs(Required(xc.MainUpKn)-Required(xf.MainUpKn)),lower=Math.Abs(Required(yc.LowerUpKn)-Required(yf.LowerUpKn)),upper=Math.Abs(Required(yc.UpperUpKn)-Required(yf.UpperUpKn));
        double coarse=Closure(xc,yc),fine=Closure(xf,yf);
        return new("CROSS_FAMILY_DIAGNOSTIC_ONLY_REVIEW_RAW_PROVENANCE_AND_CONVERGENCE",coarse,fine,main,lower,upper,"NOT_CHECKED");
    }
    static void Need(bool ok,string m){if(!ok)throw new ArgumentException(m);}
    static bool Near(double a,double b,double tolerance=1e-8)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=tolerance;
    readonly record struct P(double X,double Y,double V);
    static double Cross(P a,P b,P c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
    static double PolygonArea(IReadOnlyList<P> p)=>Math.Abs(p.Select((a,i)=>a.X*p[(i+1)%p.Count].Y-a.Y*p[(i+1)%p.Count].X).Sum())/2;
    static List<P> Clip(List<P> p,bool xaxis,double bound,bool greater)
    {
        double Coord(P a)=>xaxis?a.X:a.Y;
        bool In(P a)=>greater?Coord(a)>=bound:Coord(a)<=bound;
        var q=new List<P>();if(p.Count==0)return q;
        for(int i=0;i<p.Count;i++){
            var a=p[i];var b=p[(i+1)%p.Count];if(In(a))q.Add(a);
            if(In(a)!=In(b)){double t=(bound-Coord(a))/(Coord(b)-Coord(a));q.Add(new(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y),a.V+t*(b.V-a.V)));}
        }
        return q;
    }
    static double Integral(P[] p,double x0,double x1,double y0,double y1)
    {
        if(p.Length==4){
            double a=p.Min(v=>v.X),b=p.Max(v=>v.X),c=p.Min(v=>v.Y),d=p.Max(v=>v.Y);
            double l=Math.Max(a,x0),r=Math.Min(b,x1),bot=Math.Max(c,y0),top=Math.Min(d,y1);
            if(r<=l||top<=bot)return 0;
            double s=((l+r)/2-a)/(b-a),t=((bot+top)/2-c)/(d-c);
            double Value(double x,double y)=>p.Single(v=>v.X==x&&v.Y==y).V;
            return (r-l)*(top-bot)*((1-s)*(1-t)*Value(a,c)+s*(1-t)*Value(b,c)+s*t*Value(b,d)+(1-s)*t*Value(a,d));
        }
        var polygon=Clip(Clip(Clip(Clip(p.ToList(),true,x0,true),true,x1,false),false,y0,true),false,y1,false);
        double total=0;for(int i=1;i+1<polygon.Count;i++)total+=Math.Abs(Cross(polygon[0],polygon[i],polygon[i+1]))/2*(polygon[0].V+polygon[i].V+polygon[i+1].V)/3;
        return total;
    }
    public static Report Recover(PhysicalNativeDefinition.Definition definition,Evidence e)
    {
        var w=definition.LocalOneWayWitness??throw new ArgumentException("Require exact local diagnostic plan.");
        Need(w.Level is "Coarse" or "Fine"&&w.Segment is null,"Moment refinement/segmented side plans require separate wrench extraction; no existing demand replay.");
        var mesh=definition.Mesh;var uls=definition.Loads.Cases.Single(x=>x.LimitState=="ULS");
        Need(e.SavedFdbSha256 is {Length:64}&&e.SavedFdbSha256.All(Uri.IsHexDigit)&&e.NativeCase==uls.SafeCase&&e.StepType=="Step"&&e.Step==1&&e.Units=="kN_m_C","Require exact concurrent completed ULS extraction and saved hash.");
        Need(e.Nodes.Count==mesh.Nodes.Count&&e.Nodes.Select(n=>n.Id).Distinct().Count()==e.Nodes.Count&&e.Elements.Count>=mesh.Panels.Count&&e.Elements.Count<=2*mesh.Panels.Count&&e.Elements.Select(p=>p.Id).Distinct().Count()==e.Elements.Count,"Incomplete/duplicate native roster.");
        var nodes=e.Nodes.ToDictionary(n=>n.Id);var panels=mesh.Panels.ToDictionary(p=>p.Id);
        Need(mesh.Nodes.All(p=>nodes.TryGetValue(p.Id,out var n)&&Near(n.X,p.X)&&Near(n.Y,p.Y)&&Near(n.Z,p.Z)&&double.IsFinite(n.UzM)&&double.IsFinite(n.ReactionUpKn)),"Native node/coordinate mismatch.");
        // The initial fixture has one uniform verified compression-only k; extraction must validate actual assignment and no hidden vertical restraint.
        double k=mesh.Request.Soil.StiffnessKnPerM3;
        Need(k>0&&double.IsFinite(k),"Invalid spring stiffness.");
        var byParent=e.Elements.GroupBy(a=>a.ParentId).ToDictionary(a=>a.Key,a=>a.ToArray());
        Need(byParent.Keys.ToHashSet().SetEquals(panels.Keys),"Native parent roster mismatch.");
        var contributions=new Dictionary<string,List<(string Parent,double Force,double Weight)>>();
        foreach(var n in e.Nodes)contributions.Add(n.Id,[]);
        double globalPressure=0,localPressure=0;
        foreach(var panel in mesh.Panels){
            var expected=panel.NodeIds.ToHashSet();var group=byParent[panel.Id];
            Need(group.Length is 1 or 2,"Unqualified native parent partition.");
            var corners=panel.NodeIds.Select(id=>nodes[id]).ToArray();
            double minX=corners.Min(n=>n.X),maxX=corners.Max(n=>n.X),minY=corners.Min(n=>n.Y),maxY=corners.Max(n=>n.Y);
            double area=(maxX-minX)*(maxY-minY);
            Need(Near(area,panel.AreaM2)&&corners.All(n=>(n.X==minX||n.X==maxX)&&(n.Y==minY||n.Y==maxY)),"Unverified physical rectangle.");
            string[][] ids=group.Select(g=>g.Corners.Select(c=>c.NodeId).ToArray()).ToArray();
            Need(ids.All(g=>g.Distinct().Count()==g.Length&&g.All(expected.Contains))&&ids.SelectMany(g=>g).ToHashSet().SetEquals(expected),"Unexpected native partition nodes.");
            if(group.Length==1)Need(ids[0].Length==4,"Nonquad without complete two-triangle partition.");
            else{
                Need(ids.All(a=>a.Length==3),"Unexpected mixed partition.");
                var shared=ids[0].Intersect(ids[1]).Select(id=>nodes[id]).ToArray();
                Need(shared.Length==2&&shared[0].X!=shared[1].X&&shared[0].Y!=shared[1].Y,"Triangles do not share physical diagonal.");
            }
            foreach(var elem in group){
                Need(elem.Corners.All(c=>double.IsFinite(c.ShellJointForceUpKn)&&double.IsFinite(c.SoilPressureUpKpa)&&c.SoilPressureUpKpa>=-1e-8),"Invalid typed force/soil pressure.");
                var p=elem.Corners.Select(c=>new P(nodes[c.NodeId].X,nodes[c.NodeId].Y,c.SoilPressureUpKpa)).ToArray();
                double ea=PolygonArea(p);Need(Near(ea,area/group.Length),"Native partition area/order mismatch.");
                foreach(var v in elem.Corners)contributions[v.NodeId].Add((panel.Id,v.ShellJointForceUpKn,k*ea/p.Length));
                globalPressure+=Integral(p,minX,maxX,minY,maxY);
                localPressure+=Integral(p,w.ControlLeftXM,w.CutXM,w.BandLowerM,w.BandUpperM);
            }
        }
        var pt=uls.PointLoads.ToDictionary(p=>p.NodeId,p=>p.FzKn);
        // No finite-cut constituent node may carry an unapportioned explicit concentrated action.
        Need(pt.Keys.All(nodes.ContainsKey),"Point load node missing from native roster.");
        double residual=0,globalReaction=0;
        foreach(var n in e.Nodes){
            var a=contributions[n.Id];Need(a.Count>0,"Unconnected native node.");double expected=a.Sum(v=>v.Weight)*Math.Max(-n.UzM,0);
            Need(Near(expected,n.ReactionUpKn,Math.Max(.001,Math.Abs(expected)*.001)),"Native compression-only weighted reaction mismatch.");
            double err=Math.Abs(a.Sum(v=>v.Force)-n.ReactionUpKn-pt.GetValueOrDefault(n.Id));
            residual=Math.Max(residual,err);Need(err<=Math.Max(.001,Math.Abs(n.ReactionUpKn+pt.GetValueOrDefault(n.Id))*.001),"Typed nodal force closure mismatch.");
            globalReaction+=n.ReactionUpKn;
        }
        Need(Near(globalReaction,uls.DownKn,Math.Max(.01,Math.Abs(uls.DownKn)*.001))&&Near(globalPressure,globalReaction,Math.Max(.01,Math.Abs(globalReaction)*.01)),"Global typed spring/pressure equilibrium mismatch.");
        double LocalPointDown()=>-uls.PointLoads.Where(p=>p.X>=w.ControlLeftXM&&p.X<=w.CutXM&&p.Y>=w.BandLowerM&&p.Y<=w.BandUpperM).Sum(p=>p.FzKn);
        var uniform=uls.PanelPressures.Select(p=>p.DownwardKpa).Distinct().ToArray();
        Need(uniform.Length==1&&uls.PanelPressures.Count==mesh.Panels.Count,"Only explicitly verified uniform applied pressure supported in first witness.");
        double applied=LocalPointDown()+uniform[0]*(w.CutXM-w.ControlLeftXM)*(w.BandUpperM-w.BandLowerM);
        double Flow(bool xaxis,double at,double from,double to,bool negative){
            var axis=e.Nodes.Select(n=>xaxis?n.X:n.Y).Distinct().Order().ToArray();var other=e.Nodes.Select(n=>xaxis?n.Y:n.X).Distinct().Order().ToArray();
            int i=Array.FindIndex(axis,v=>Near(v,at));Need(i>0&&i<axis.Length-1&&Near(axis[i]-axis[i-1],axis[i+1]-axis[i]),"Native cut not aligned with equal normal halves.");
            var selected=new List<double>();double width=0;
            for(int j=0;j<other.Length;j++){
                double a=j==0?other[0]:(other[j-1]+other[j])/2,b=j==other.Length-1?other[^1]:(other[j]+other[j+1])/2;
                if(b<=from+1e-9||a>=to-1e-9)continue;
                Need(a>=from-1e-9&&b<=to+1e-9,"Endpoint intersects partial nodal dual; no extrapolation.");
                selected.Add(other[j]);width+=b-a;
            }
            Need(Near(width,to-from),"Incomplete finite cut dual coverage.");
            double total=0;
            foreach(double s in selected){
                var n=e.Nodes.Single(v=>Near(xaxis?v.X:v.Y,at)&&Near(xaxis?v.Y:v.X,s));
                Need(!pt.ContainsKey(n.Id),"Concentrated point action on finite cut; ownership unresolved.");
                var all=contributions[n.Id];var side=all.Where(v=>negative?(xaxis?panels[v.Parent].X:panels[v.Parent].Y)<at:(xaxis?panels[v.Parent].X:panels[v.Parent].Y)>at).ToArray();
                Need(side.Length>0&&side.Length<all.Count,"Incomplete opposite side connectivity.");
                double share=n.ReactionUpKn*side.Sum(v=>v.Weight)/all.Sum(v=>v.Weight);
                double f=side.Sum(v=>v.Force)-share;
                // Native side force convention matches manufactured signed region result; no absolute-value or sign reversal.
                total+=f;
            }
            return total;
        }
        double? main=null,lower=null,upper=null;
        if(w.Family=="XMain")main=Flow(true,w.CutXM,w.BandLowerM,w.BandUpperM,true);
        else{lower=Flow(false,w.BandLowerM,w.ControlLeftXM,w.CutXM,false);upper=Flow(false,w.BandUpperM,w.ControlLeftXM,w.CutXM,true);}
        return new(w.Family,w.Level,e.SavedFdbSha256,e.NativeCase,main,lower,upper,applied,localPressure,globalReaction,globalPressure,residual,
            "STAGED_SINGLE_NATIVE_WITNESS_CROSS_FAMILY_NOT_CHECKED","NOT_CHECKED_ACTUAL_DEPTH_REINFORCEMENT_AND_CODE");
    }
}
