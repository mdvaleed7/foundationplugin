using FoundationDesigner.Core.Analysis;
using FoundationDesigner.Core.Meshing;
namespace FoundationDesigner.ETABS;

/// <summary>Four predeclared diagnostic meshes for the C2 finite left-side cut of the reviewed synthetic raft.
/// A requested depth is a geometry input, NOT verified reinforcement or capacity.</summary>
public static class LocalOneWayMeshWitness
{
    public sealed record Request(string Family,string Level,string Joint,double RequestedDepthM,double BandLowerM,double BandUpperM,int? Segment=null);
    public sealed record Report(string Family,string Level,string Joint,double FaceXM,double CutXM,double RequestedDepthM,double BandLowerM,double BandUpperM,
        double ControlLeftXM,int PlannedPanels,double MinimumIntervalM,double MaxAspect,string DepthStatus,string DesignStatus,int? Segment=null,double? RefinedTransverseFromM=null,double? RefinedTransverseToM=null,double? MaximumTransverseDualM=null);
    public sealed record Plan(MultiRaftHandoff.MeshStations Stations,Report Summary);
    const double Eps=1e-9;
    static void Need(bool ok,string message){if(!ok)throw new ArgumentException(message);}
    static bool Near(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<Eps;
    public static Plan Prepare(MultiRaftHandoff.Plan baseline,PhysicalRaftRegions.Request physical,
        IReadOnlyList<PhysicalNativeDefinition.WallFootprint> walls,IReadOnlyList<double> sx,IReadOnlyList<double> sy,Request r)
    {
        Need(r.Family is "XMain" or "YSide" && r.Level is "Coarse" or "Fine" or "Moment75" or "Moment37p5","Unknown diagnostic witness family/level.");
        var g=baseline.Request.Geometry;var b=physical.Base;var q=b.Plan;
        Need(Near(q.X0,-4)&&Near(q.X1,4)&&Near(q.Y0,-3)&&Near(q.Y1,3)&&Near(g.Thickness,.6)&&Near(g.TargetPanel,.2)
            &&baseline.Request.Footprints.Count==2&&walls.Count==1&&physical.Pedestals.Count==2
            &&r.Joint=="3"&&Near(r.RequestedDepthM,.542)&&Near(r.BandLowerM,-.6)&&Near(r.BandUpperM,.6),
            "Only reviewed synthetic C2 diagnostic geometry permitted; no general design or actual depth credit.");
        var footprints=baseline.Request.Footprints.Select(f=>{
            var j=baseline.Request.Source.Joints.Single(n=>n.JointId==f.JointId);
            double x=f.ReferenceX??j.GlobalXM,y=f.ReferenceY??j.GlobalYM;
            return (f.JointId,X:x,Y:y,Rect:new PhysicalRaftRegions.Rect(x-f.LengthX/2,x+f.LengthX/2,y-f.WidthY/2,y+f.WidthY/2));
        }).ToArray();
        var c=footprints.Single(f=>f.JointId==r.Joint);
        Need(Near(c.X,3)&&Near(c.Y,0)&&Near(c.Rect.X0,2.7)&&Near(c.Rect.Y0,-.4)&&Near(c.Rect.Y1,.4),"Wrong C2 footprint.");
        var cut=c.Rect.X0-r.RequestedDepthM;var lo=r.BandLowerM;var hi=r.BandUpperM;
        bool CrossX(PhysicalRaftRegions.Rect p)=>cut>=p.X0-Eps&&cut<=p.X1+Eps&&hi>=p.Y0-Eps&&lo<=p.Y1+Eps;
        bool CrossY(PhysicalRaftRegions.Rect p,double y)=>y>=p.Y0-Eps&&y<=p.Y1+Eps&&cut>=p.X0-Eps&&q.X0<=p.X1+Eps;
        var allFootprints=footprints.Select(f=>f.Rect).Concat(walls.Select(w=>w.Plan));
        Need(allFootprints.All(p=>!CrossX(p)&&!CrossY(p,lo)&&!CrossY(p,hi))&&physical.Pedestals.All(p=>!CrossX(p.Plan)),
            "A cut intersects a loaded footprint or the main cut intersects a thickness transition.");
        var x=footprints.SelectMany(f=>new[]{f.Rect.X0,f.X,f.Rect.X1}).Concat(sx).Append(g.CenterX)
            .Concat(baseline.DesignStrips.Where(s=>s.Layer=="B").SelectMany(s=>new[]{s.BandLowerM,s.StartX,s.BandUpperM})).Distinct().ToList();
        var y=footprints.SelectMany(f=>new[]{f.Rect.Y0,f.Y,f.Rect.Y1}).Concat(sy).Append(g.CenterY)
            .Concat(baseline.DesignStrips.Where(s=>s.Layer=="A").SelectMany(s=>new[]{s.BandLowerM,s.StartY,s.BandUpperM})).Distinct().ToList();
        bool moment=r.Level is "Moment75" or "Moment37p5";
        bool main=r.Family=="XMain";
        Need(moment?(main?r.Segment is null:r.Segment is >=1 and <=4):r.Segment is null,"Only segmented Y-side moment refinement accepts segment 1..4.");
        double? transLo=null,transHi=null,transMax=null;
        var refineX=new List<ConformingTensorMesh.Band>();var refineY=new List<ConformingTensorMesh.Band>();
        var target=moment?(main?.18:.2):r.Level=="Coarse"?.2:.16;
        double ordinaryD=r.Level=="Coarse"?.05:.025;
        void Protect(List<double> a,double v,bool aligned,double d){
            Need(!a.Any(w=>w>v-d+Eps&&w<v+d-Eps),"Required physical line conflicts with the stagger bracket.");
            a.Add(v-d);a.Add(v+d);if(aligned)a.Add(v);
        }
        const double normalD=.025,dualD=.01875;
        if(!moment){Protect(x,cut,main,ordinaryD);Protect(y,lo,!main,ordinaryD);Protect(y,hi,!main,ordinaryD);}
        else{
            transMax=r.Level=="Moment75"?.075:.0375;
            if(main){
                transLo=lo;transHi=hi;
                Protect(x,cut,true,normalD);Protect(y,lo,false,dualD);Protect(y,hi,false,dualD);
                refineY.Add(new(lo-dualD,hi+dualD,transMax.Value));
            }
            else{
                // Four non-overlapping physical side windows. Their endpoints are shared coordinates, not overlapping nodal contributions.
                // Splits avoid exact load/column/wall/strip control lines; each witness refines only one transverse window.
                double[] bounds=[q.X0,-2.45,-.9,.75,cut];var i=r.Segment!.Value-1;
                transLo=bounds[i];transHi=bounds[i+1];
                Protect(y,lo,true,normalD);Protect(y,hi,true,normalD);
                if(i>0)Protect(x,transLo.Value,false,dualD);
                Protect(x,transHi.Value,false,dualD);
                refineX.Add(new(i==0?transLo.Value:transLo.Value-dualD,transHi.Value+dualD,transMax.Value));
            }
        }
        // Partition source regions exactly. The demand side of the cut may cross a pedestal, but the main cut must not.
        var tx=physical.Pedestals.SelectMany(p=>new[]{p.Plan.X0,p.Plan.X1}).Append(q.X0).Append(q.X1).Distinct().Order().ToArray();
        var ty=physical.Pedestals.SelectMany(p=>new[]{p.Plan.Y0,p.Plan.Y1}).Append(q.Y0).Append(q.Y1).Distinct().Order().ToArray();
        var tiles=new List<ConformingTensorMesh.Tile>();
        for(int i=1;i<tx.Length;i++)for(int j=1;j<ty.Length;j++){
            var p=physical.Pedestals.SingleOrDefault(p=>tx[i-1]>=p.Plan.X0&&tx[i]<=p.Plan.X1&&ty[j-1]>=p.Plan.Y0&&ty[j]<=p.Plan.Y1)??b;
            tiles.Add(new(p.Id,tx[i-1],tx[i],ty[j-1],ty[j]));
        }
        var mesh=ConformingTensorMesh.Create(new(tiles,x.Distinct().ToArray(),y.Distinct().ToArray(),refineX,refineY,footprints.Select(f=>new ConformingTensorMesh.Anchor(f.JointId,f.X,f.Y)).ToArray(),target,.0125,10));
        void Verify(IReadOnlyList<double> a,double v,bool aligned,double d){
            var i=a.ToList().FindIndex(w=>Near(w,v-d));Need(i>=0&&i+(aligned?2:1)<a.Count,"Missing stagger bracket.");
            Need(Near(a[i+(aligned?2:1)],v+d)&&(!aligned||Near(a[i+1],v))&&
                (aligned||!a.Any(w=>Near(w,v))),"Exact adjacent half-cell or equal normal cells required.");
        }
        double? maxDual=null;
        if(!moment){Verify(mesh.U,cut,main,ordinaryD);Verify(mesh.V,lo,!main,ordinaryD);Verify(mesh.V,hi,!main,ordinaryD);}
        else{
            if(main)Verify(mesh.U,cut,true,normalD);
            else{Verify(mesh.V,lo,true,normalD);Verify(mesh.V,hi,true,normalD);}
            var axis=main?mesh.V:mesh.U;double sum=0;maxDual=0;
            for(int i=0;i<axis.Count;i++){
                double dualLo=i==0?axis[0]:(axis[i-1]+axis[i])/2,dualHi=i==axis.Count-1?axis[^1]:(axis[i]+axis[i+1])/2;
                if(dualHi<=transLo!.Value+Eps||dualLo>=transHi!.Value-Eps)continue;
                Need(dualLo>=transLo.Value-Eps&&dualHi<=transHi.Value+Eps,"Partial dual node at moment refinement window endpoint.");
                sum+=dualHi-dualLo;maxDual=Math.Max(maxDual.Value,dualHi-dualLo);
            }
            Need(Near(sum,transHi!.Value-transLo!.Value)&&maxDual.Value<=transMax!.Value+Eps,"Moment transverse dual width/coverage failure.");
        }
        Need(sx.All(mesh.U.Contains)&&sy.All(mesh.V.Contains),"Physical/load line lost.");
        return new(new(mesh.U,mesh.V,true),new(r.Family,r.Level,r.Joint,c.Rect.X0,cut,r.RequestedDepthM,lo,hi,q.X0,
            mesh.Cells.Count,mesh.MinimumIntervalM,mesh.LargestAspectRatio,"PROPOSED_QA_DEPTH_ONLY",moment?"PLAN_ONLY_MOMENT_WRENCH_NOT_CHECKED":"NOT_CHECKED_NATIVE_DEMAND_AND_REINFORCEMENT",r.Segment,transLo,transHi,maxDual));
    }
}
