using FoundationDesigner.Core.Analysis;
namespace FoundationDesigner.ETABS;
/// <summary>Rectangular interior candidate cut/perimeter geometry for reviewed local actual reinforcement depths; not demand or capacity verification.</summary>
public static class PhysicalCriticalSections
{
    public record Depth(string RegionId,string Face,double DxM,double DyM,string ReviewedActualLayerEvidence);
    public record Request(PhysicalNativeDefinition.Manifest Model,string Joint,string? DropRegionId,bool OuterDropPerimeterApplicableReviewed,bool SolidNoOpeningsReviewed,IReadOnlyList<Depth> Depths,string ReviewEvidence);
    public record Perimeter(string Location,string RegionId,string Face,double Dm,double X0,double X1,double Y0,double Y1,double B0m,double AreaM2,string Status);
    public record Cut(string Location,string RegionId,string Face,string Axis,string Side,double Dm,double StationM,string Status);
    public record Result(IReadOnlyList<Perimeter> Perimeters,IReadOnlyList<Cut> Cuts,string OverallDesign,string Limitations);
    static void Need([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool ok,string why){if(!ok)throw new ArgumentException(why);}
    static bool Inside(PhysicalRaftRegions.Rect inner,PhysicalRaftRegions.Rect outer)=>inner.X0>outer.X0&&inner.X1<outer.X1&&inner.Y0>outer.Y0&&inner.Y1<outer.Y1;
    static bool Intersect(PhysicalRaftRegions.Rect a,PhysicalRaftRegions.Rect b)=>a.X0<=b.X1&&b.X0<=a.X1&&a.Y0<=b.Y1&&b.Y0<=a.Y1;
    static PhysicalRaftRegions.Rect Grow(PhysicalRaftRegions.Rect a,double d)=>new(a.X0-d,a.X1+d,a.Y0-d,a.Y1+d);
    static PhysicalRaftRegions.Rect Box(ColumnLoadPreview.Footprint f)=>new(f.X-f.LengthX/2,f.X+f.LengthX/2,f.Y-f.WidthY/2,f.Y+f.WidthY/2);
    public static Result Create(Request r)
    {
        Need(r is not null&&r.SolidNoOpeningsReviewed&&!string.IsNullOrWhiteSpace(r.ReviewEvidence)&&r.Depths is not null,"Explicit reviewed solid interior geometry and local actual rebar depths required.");
        var p=PhysicalNativeDefinition.Prepare(r.Model);var g=r.Model.Geometry;var col=p.Loads.Footprints.Single(f=>f.Joint==r.Joint);var c=Box(col);
        var pad=r.DropRegionId is null?null:g.Pedestals.Single(d=>d.Id==r.DropRegionId);
        Need((pad is null&&!r.OuterDropPerimeterApplicableReviewed)||(pad is not null&&r.OuterDropPerimeterApplicableReviewed&&Inside(c,pad.Plan)),"Explicit applicable outer section and physical drop containing column required; unsupported scope held.");
        if(pad is null)Need(!g.Pedestals.Any(x=>Intersect(x.Plan,c)),"Column overlaps a region; select reviewed physical drop.");
        var inner=pad??g.Base;
        var all=pad is null?new[]{inner}:new[]{inner,g.Base};
        Need(r.Depths.Count==2*all.Length&&r.Depths.Select(x=>(x.RegionId,x.Face)).Distinct().Count()==r.Depths.Count&&r.Depths.All(x=>x.Face is "Top" or "Bottom"&&!string.IsNullOrWhiteSpace(x.ReviewedActualLayerEvidence)&&all.Any(a=>a.Id==x.RegionId&&double.IsFinite(x.DxM)&&double.IsFinite(x.DyM)&&x.DxM>0&&x.DyM>0&&x.DxM<a.TopM-a.BottomM&&x.DyM<a.TopM-a.BottomM)),"Provide actual reviewed directional depths for each face of every relevant region.");
        var perimeters=new List<Perimeter>();var cuts=new List<Cut>();
        void Add(string label,PhysicalRaftRegions.Rect load,PhysicalRaftRegions.Region region){
            foreach(var face in new[]{"Top","Bottom"}){
                var d=r.Depths.Single(x=>x.RegionId==region.Id&&x.Face==face);double dp=(d.DxM+d.DyM)/2;var expanded=Grow(load,dp/2);
                bool geometry=Inside(expanded,region.Plan)&&!g.Pedestals.Any(q=>q.Id!=pad?.Id&&Intersect(q.Plan,expanded))&&!p.Loads.Footprints.Any(f=>f.Joint!=r.Joint&&Intersect(Box(f),expanded))&&!p.WallFootprints.Any(w=>Intersect(w.Plan,expanded));
                // Outer rectangle is around the explicit pad; its ring is in base. Inner candidate must stay in same local depth.
                string status=geometry?"GEOMETRY_CANDIDATE_ONLY_NOT_CHECKED":"NOT_CHECKED_REGION_EDGE_OR_ADJACENT_LOAD";
                perimeters.Add(new(label,region.Id,face,dp,expanded.X0,expanded.X1,expanded.Y0,expanded.Y1,2*((expanded.X1-expanded.X0)+(expanded.Y1-expanded.Y0)),expanded.Area,status));
                foreach(var side in new[]{-1,1})foreach(var axis in new[]{"X","Y"}){
                    double dd=axis=="X"?d.DxM:d.DyM,station=axis=="X"?(side<0?load.X0-dd:load.X1+dd):(side<0?load.Y0-dd:load.Y1+dd);
                    var span=axis=="X"?new PhysicalRaftRegions.Rect(station-1e-9,station+1e-9,load.Y0,load.Y1):new PhysicalRaftRegions.Rect(load.X0,load.X1,station-1e-9,station+1e-9);
                    bool within=Inside(span,region.Plan)&&!g.Pedestals.Any(q=>q.Id!=pad?.Id&&Intersect(q.Plan,span))&&!p.Loads.Footprints.Any(f=>f.Joint!=r.Joint&&Intersect(Box(f),span))&&!p.WallFootprints.Any(w=>Intersect(w.Plan,span));
                    cuts.Add(new(label,region.Id,face,axis,side<0?"Minus":"Plus",dd,station,within?"STATION_ONLY_NOT_CHECKED_LOCAL_WIDTH_AND_TRACTION":"NOT_CHECKED_REGION_EDGE_OR_ADJACENT_LOAD"));
                }
            }
        }
        Add("ColumnFace",c,inner);if(pad is not null)Add("DropEdge",pad.Plan,g.Base);
        return new(perimeters,cuts,"NOT_CHECKED","Geometry candidates only. No load relief or moment-transfer calculation, no local traction/equilibrium, no final d/c, no wall/end/edge/opening/pedestal reinforcement or punching capacity. Applicable critical perimeters require reviewed code basis and actual native solver/mesh evidence.");
    }
}
