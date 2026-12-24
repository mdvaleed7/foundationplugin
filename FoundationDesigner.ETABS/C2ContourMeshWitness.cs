namespace FoundationDesigner.ETABS;

/// <summary>Exact synthetic C2 contour witness only; local tensor bands, not full-raft refinement.</summary>
public static class C2ContourMeshWitness
{
    public sealed record Request(string Mode);
    public sealed record Report(string Scope,string Mode,int BasePanels,int WitnessPanels,int XIntervals,int YIntervals,
        double MaxLocalDxM,double MaxLocalDyM,double MaxFarDxM,double MaxFarDyM,bool ActiveContourIsMeshAligned,bool RetainsCoarseLinesExceptReviewedNearDuplicates,int RelocatedNearCoincidentLines,double MinimumCellIntervalM,string NativeValidation);
    public sealed record Plan(MultiRaftHandoff.MeshStations Stations,Report Summary);
    private readonly record struct Band(double Start,double End);
    private const double Eps=1e-9;
    private static bool Near(double x,double y)=>double.IsFinite(x)&&double.IsFinite(y)&&Math.Abs(x-y)<=Eps;
    private static void Need(bool x,string error){if(!x)throw new ArgumentException(error);}
    public static Plan Prepare(MultiRaftHandoff.Plan baseline,Request q)
    {
        Need(q.Mode is "ALIGNED_083" or "ALIGNED_042" or "SHIFTED_042","Unknown C2 contour witness mode.");
        var x=baseline.Nodes.Select(n=>n.X).Distinct().Order().ToArray();var y=baseline.Nodes.Select(n=>n.Y).Distinct().Order().ToArray();
        var g=baseline.Request.Geometry;
        Need(x.Length==51&&y.Length==41&&baseline.Panels.Count==2000&&Near(x[0],-4)&&Near(x[^1],4)&&Near(y[0],-3)&&Near(y[^1],3)&&
            Near(g.ShellZ,0)&&Near(g.Thickness,.6)&&Near(g.TargetPanel,.2)&&baseline.Cases.Count==2&&baseline.DesignStrips.Count==14,
            "Only the exact reviewed 2,000-panel synthetic fixed-contour base geometry is qualified.");
        Need(baseline.Request.Footprints.Count==2&&baseline.Request.Footprints.Any(f=>Near(f.LengthX,.6)&&Near(f.WidthY,.8)&&baseline.Request.Source.Joints.Any(j=>j.JointId==f.JointId&&Near(f.ReferenceX??j.GlobalXM,3)&&Near(f.ReferenceY??j.GlobalYM,0)))&&
            baseline.Nodes.Any(n=>Near(n.X,3)&&Near(n.Y,0)&&Near(n.Z,0)),"Missing reviewed C2 footprint/centre.");
        Band[] xBands=[new(2.333,2.533),new(3.9,4)];
        Band[] yBands=[new(-.767,-.567),new(.567,.767)];
        double[] xContour=[2.433];double[] yContour=[-.667,.667];
        bool shifted=q.Mode=="SHIFTED_042";
        double target=q.Mode=="ALIGNED_083"?.083:.042;
        int relocated=0;
        double[] RevisedBaseline(double[] source,double[] contour)
        {
            var r=source.ToList();
            foreach(double c in contour){
                var near=r.Where(v=>Math.Abs(v-c)<.01).ToArray();
                Need(near.Length<=1,"Multiple near-coincident baseline lines around fixed contour.");
                if(near.Length==1){
                    var pos=r.IndexOf(near[0]);
                    double replacement=shifted?c+Math.Sign(c)*.020:c;
                    if(r[pos]!=replacement){r[pos]=replacement;relocated++;}
                }
            }
            return r.Order().ToArray();
        }
        var bx=RevisedBaseline(x,xContour);var by=RevisedBaseline(y,yContour);
        Band[] Snap(double[] axis,Band[] windows)=>windows.Select(w=>{
            double NearKnot(double v)=>axis.OrderBy(a=>Math.Abs(a-v)).First() is double n&&Math.Abs(n-v)<.012?n:v;
            return new Band(NearKnot(w.Start),NearKnot(w.End));
        }).ToArray();
        xBands=Snap(bx,xBands);yBands=Snap(by,yBands);
        double[] Refined(double[] source,Band[] bands,double[] contour)
        {
            var control=source.Concat(bands.SelectMany(n=>new[]{n.Start,n.End})).Concat(shifted?[]:contour).Distinct().Order().ToArray();
            bool Local(double lo,double hi)=>bands.Any(w=>lo>=w.Start-Eps&&hi<=w.End+Eps);
            var result=new List<double>{control[0]};
            for(int i=1;i<control.Length;i++){
                double lo=control[i-1],hi=control[i];
                if(Local(lo,hi)){
                    var coarse=Split([lo,hi],.083,false);
                    var nested=q.Mode=="ALIGNED_083"?coarse:shifted?Split([lo,hi],.042,true):Split(coarse,.042,false);
                    result.AddRange(nested.Skip(1));
                }else result.Add(hi);
            }
            return result.ToArray();
        }
        var rx=Refined(bx,xBands,xContour);var ry=Refined(by,yBands,yContour);
        int nx=rx.Length-1,ny=ry.Length-1;
        Need(nx*ny is >2000 and <=4096&&rx.Length<=100&&ry.Length<=100,"C2 refinement exceeds existing model/axis limits.");
        bool aligned=xContour.All(v=>rx.Any(w=>Near(w,v)))&&yContour.All(v=>ry.Any(w=>Near(w,v)));
        Need(aligned==!shifted&&bx.All(v=>rx.Contains(v))&&by.All(v=>ry.Contains(v)),"Unreviewed base line loss or differing contour alignment.");
        var (lx,fx,ix)=Check(bx,rx,xBands,target);var (ly,fy,iy)=Check(by,ry,yBands,target);
        return new(new(rx,ry,true),new("LOCAL_TENSOR_BANDS_AROUND_FIXED_C2_U_NOT_FULL_GLOBAL_REFINEMENT",q.Mode,2000,nx*ny,nx,ny,lx,ly,fx,fy,aligned,true,relocated,Math.Min(ix,iy),"NOT_CHECKED_NATIVE_GENERATION_AND_CONVERGENCE"));
    }
    private static double[] Split(double[] stations,double limit,bool shifted)
    {
        var r=new List<double>{stations[0]};
        for(int i=1;i<stations.Length;i++){
            double lo=stations[i-1],hi=stations[i];var n=(int)Math.Ceiling((hi-lo)/limit-1e-10);
            if(n>1&&shifted){
                // Offset internal knots in alternate original intervals, retaining corners and maximum interval bound.
                double nominal=(hi-lo)/(n+1);
                for(int j=1;j<=n;j++)r.Add(lo+(j+.20)*nominal);
            }else for(int j=1;j<n;j++)r.Add(lo+(hi-lo)*j/n);
            r.Add(hi);
        }
        return r.ToArray();
    }
    private static (double local,double far,double min) Check(double[] baseline,double[] refined,Band[] b,double maximum)
    {
        double local=0,far=0,min=double.PositiveInfinity;
        for(int i=1;i<refined.Length;i++){
            double lo=refined[i-1],hi=refined[i],gap=hi-lo;
            min=Math.Min(min,gap);
            Need(gap>=.012,"Near-duplicate lines create an unqualified slab shell sliver.");
            bool selected=b.Any(w=>lo>=w.Start-Eps&&hi<=w.End+Eps);
            if(selected){Need(gap<=maximum+Eps,"Target local spacing not met.");local=Math.Max(local,gap);}
            else{
                Need(baseline.Contains(lo)||b.Any(w=>Near(w.Start,lo)||Near(w.End,lo)),"Unapproved far-field line.");
                Need(baseline.Contains(hi)||b.Any(w=>Near(w.Start,hi)||Near(w.End,hi)),"Unapproved far-field line.");
                far=Math.Max(far,gap);
            }
        }
        return (local,far,min);
    }
    public static void VerifyPhysicalParity(PhysicalNativeDefinition.Definition before,PhysicalNativeDefinition.Definition after,Report witness)
        =>VerifyPhysicalParity(before,after,witness.WitnessPanels);
    internal static void VerifyPhysicalParity(PhysicalNativeDefinition.Definition before,PhysicalNativeDefinition.Definition after,int expectedPanels)
    {
        Need(before.Mesh.Request.Geometry==after.Mesh.Request.Geometry&&before.Mesh.Request.Soil==after.Mesh.Request.Soil&&before.Mesh.Request.Material==after.Mesh.Request.Material&&before.Mesh.Request.Footprints.SequenceEqual(after.Mesh.Request.Footprints)&&before.Mesh.Request.AdditionalPressures.SequenceEqual(after.Mesh.Request.AdditionalPressures)&&Near(before.Physical.AreaM2,after.Physical.AreaM2)&&Near(before.Physical.VolumeM3,after.Physical.VolumeM3)&&
            Near(before.Physical.WeightKn,after.Physical.WeightKn)&&Near(before.UnitWeightKnM3,after.UnitWeightKnM3)&&before.WallRowsPerCase==after.WallRowsPerCase&&
            before.WallFootprints.SequenceEqual(after.WallFootprints)&&before.Mesh.DesignStrips.Select(s=>(s.Name,s.Layer,s.BandLowerM,s.BandUpperM)).SequenceEqual(after.Mesh.DesignStrips.Select(s=>(s.Name,s.Layer,s.BandLowerM,s.BandUpperM)))&&after.Mesh.Panels.Count==expectedPanels,
            "Witness changed physical inputs, strain domain or mesh identity.");
        foreach(var g in before.PanelRegions.GroupBy(p=>p.RegionId)){
            var n=after.PanelRegions.Where(p=>p.RegionId==g.Key).ToArray();
            Need(n.Length>0&&Near(g.Sum(v=>v.AreaM2),n.Sum(v=>v.AreaM2))&&Near(g.Sum(v=>v.VolumeM3),n.Sum(v=>v.VolumeM3)),"Witness changed a physical region measure.");
        }
        foreach(var source in before.Loads.Cases){
            var n=after.Loads.Cases.Single(c=>c.SafeCase==source.SafeCase);
            Need(source.Factor==n.Factor&&source.SourceCase==n.SourceCase&&source.LimitState==n.LimitState&&Near(source.DownKn,n.DownKn)&&Near(source.MxKnM,n.MxKnM)&&Near(source.MyKnM,n.MyKnM)&&
                source.PointLoads.Select(l=>l with{NodeId=""}).SequenceEqual(n.PointLoads.Select(l=>l with{NodeId=""})),"Witness changed signed source/point loads or exact SLS/ULS state.");
            var o=before.Mesh.Cases.Single(v=>v.SafeCase==source.SafeCase);var r=after.Mesh.Cases.Single(v=>v.SafeCase==source.SafeCase);
            Need(source.PanelPressures.Select(v=>v.DownwardKpa).Distinct().SequenceEqual(n.PanelPressures.Select(v=>v.DownwardKpa).Distinct())&&source.PanelPressures.Select(v=>v.DownwardKpa).Distinct().Count()==1&&source.PanelPressures.Count==before.Mesh.Panels.Count&&n.PanelPressures.Count==after.Mesh.Panels.Count&&
                o.SafePattern==r.SafePattern&&o.Factor==r.Factor&&o.AlreadyCombined&&r.AlreadyCombined&&Near(o.VerticalDownKn,r.VerticalDownKn)&&Near(o.MxKnM,r.MxKnM)&&Near(o.MyKnM,r.MyKnM),"Witness changed distributed pressure or force/moment balance.");
        }
    }
}
