namespace FoundationDesigner.Core.Analysis;

/// <summary>Offline physical-region partition and conservative volume/self-weight audit. No native overlap semantics assumed.</summary>
public static class PhysicalRaftRegions
{
    public record Rect(double X0,double X1,double Y0,double Y1)
    {
        public double Area=>(X1-X0)*(Y1-Y0);
    }
    public record Region(string Id,Rect Plan,double BottomM,double TopM,string Material,double UnitWeightKnM3,string ReviewedGeometry);
    public record Request(Region Base,IReadOnlyList<Region> Pedestals,double TargetMeshM,double NominalStripWidthM,bool SelfWeightAlreadyInSource,string ReviewedWeightTreatment);
    public record Cell(Rect Plan,string RegionId,double BottomM,double TopM,string Material,double VolumeM3,double WeightKn);
    public record Strip(string Axis,double FromM,double ToM);
    public record Plan(IReadOnlyList<Cell> Cells,IReadOnlyList<Strip> Strips,double AreaM2,double VolumeM3,double WeightKn,double ExplicitAdditionalWeightKn,
        double CentroidXM,double CentroidYM,string NativeStatus);
    static bool Fin(double x)=>double.IsFinite(x);
    static bool Pos(double x)=>Fin(x)&&x>0;
    static bool Good(Rect r)=>r!=null&&new[]{r.X0,r.X1,r.Y0,r.Y1}.All(Fin)&&r.X1>r.X0&&r.Y1>r.Y0&&Pos(r.Area);
    static bool Overlap(Rect a,Rect b)=>a.X0<b.X1&&b.X0<a.X1&&a.Y0<b.Y1&&b.Y0<a.Y1;
    static bool Inside(Rect a,Rect b)=>a.X0>=b.X0&&a.X1<=b.X1&&a.Y0>=b.Y0&&a.Y1<=b.Y1;
    static bool Valid(Region r)=>r!=null&&!string.IsNullOrWhiteSpace(r.Id)&&Good(r.Plan)&&Fin(r.BottomM)&&Fin(r.TopM)&&r.TopM>r.BottomM&&
        !string.IsNullOrWhiteSpace(r.Material)&&Pos(r.UnitWeightKnM3)&&!string.IsNullOrWhiteSpace(r.ReviewedGeometry);
    public static Plan Create(Request q)
    {
        if(q is null||!Valid(q.Base)||q.Pedestals is null||q.Pedestals.Count>100||string.IsNullOrWhiteSpace(q.ReviewedWeightTreatment)||!Pos(q.TargetMeshM)||!Pos(q.NominalStripWidthM)||
            q.Pedestals.Any(p=>!Valid(p)||!Inside(p.Plan,q.Base.Plan)||p.BottomM!=q.Base.BottomM||p.TopM<q.Base.TopM||p.Material!=q.Base.Material||p.UnitWeightKnM3!=q.Base.UnitWeightKnM3)||
            q.Pedestals.Select(p=>p.Id).Append(q.Base.Id).Distinct().Count()!=q.Pedestals.Count+1)
            throw new ArgumentException("Require explicit common-bottom same-material solid upward thickening rectangles with reviewed elevations; unsupported stepped bottoms/mixed layers/polygons rejected.");
        for(int i=0;i<q.Pedestals.Count;i++)for(int j=i+1;j<q.Pedestals.Count;j++)if(Overlap(q.Pedestals[i].Plan,q.Pedestals[j].Plan))throw new ArgumentException("Pedestal regions overlap; do not guess priority.");
        var b=q.Base.Plan;var xx=Stations(b.X0,b.X1,q.Pedestals.SelectMany(p=>new[]{p.Plan.X0,p.Plan.X1}),q.TargetMeshM);var yy=Stations(b.Y0,b.Y1,q.Pedestals.SelectMany(p=>new[]{p.Plan.Y0,p.Plan.Y1}),q.TargetMeshM);
        if((long)(xx.Length-1)*(yy.Length-1)>4096)throw new ArgumentException("Too many mesh cells.");
        var cells=new List<Cell>();
        for(int i=0;i<xx.Length-1;i++)for(int j=0;j<yy.Length-1;j++){
            var rect=new Rect(xx[i],xx[i+1],yy[j],yy[j+1]);
            var p=q.Pedestals.SingleOrDefault(p=>Inside(rect,p.Plan))??q.Base;
            var vol=rect.Area*(p.TopM-p.BottomM);var w=vol*p.UnitWeightKnM3;
            if(!Pos(vol)||!Pos(w))throw new ArgumentException("Invalid physical volume/weight.");cells.Add(new(rect,p.Id,p.BottomM,p.TopM,p.Material,vol,w));
        }
        double baseV=b.Area*(q.Base.TopM-q.Base.BottomM),extra=q.Pedestals.Sum(p=>p.Plan.Area*(p.TopM-q.Base.TopM));
        double volSum=cells.Sum(p=>p.VolumeM3),area=cells.Sum(p=>p.Plan.Area),weight=cells.Sum(p=>p.WeightKn);
        if(Math.Abs(area-b.Area)>1e-8*Math.Max(1,b.Area)||Math.Abs(volSum-baseV-extra)>1e-8*Math.Max(1,baseV+extra)||Math.Abs(weight-(baseV+extra)*q.Base.UnitWeightKnM3)>1e-8*Math.Max(1,weight))throw new ArgumentException("Independent area, volume and weight mismatch.");
        var strips=Strips("X",b.Y0,b.Y1,q.NominalStripWidthM).Concat(Strips("Y",b.X0,b.X1,q.NominalStripWidthM)).ToArray();
        return new(cells,strips,area,volSum,weight,q.SelfWeightAlreadyInSource?0:weight,cells.Sum(c=>c.WeightKn*(c.Plan.X0+c.Plan.X1)/2)/weight,cells.Sum(c=>c.WeightKn*(c.Plan.Y0+c.Plan.Y1)/2)/weight,"NOT_CHECKED_NATIVE_DEFINITION");
    }
    static double[] Stations(double lo,double hi,IEnumerable<double> mandatory,double target){
        var stations=mandatory.Append(lo).Append(hi).Distinct().Order().ToArray();var output=new List<double>{lo};
        for(int i=1;i<stations.Length;i++){
            var span=stations[i]-stations[i-1];double nd=Math.Ceiling(span/target);if(!Pos(span)||!Pos(nd)||nd>4096||output.Count+nd>4097)throw new ArgumentException("Invalid or excessive mesh subdivisions.");int n=(int)nd;
            for(int j=1;j<=n;j++)output.Add(j==n?stations[i]:stations[i-1]+span*j/n);
        }return output.ToArray();
    }
    static IEnumerable<Strip> Strips(string axis,double lo,double hi,double w){
        var count=Math.Ceiling((hi-lo)/w);if(!Pos(count)||count>4096)throw new ArgumentException("Excessive strips.");
        for(int i=0;i<(int)count;i++){double a=lo+i*w,b=Math.Min(hi,lo+(i+1)*w);if(b>a)yield return new(axis,a,b);}
    }
}
