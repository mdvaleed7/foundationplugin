using FoundationDesigner.Core.Analysis;
namespace FoundationDesigner.ETABS;

/// <summary>Offline local-band reinforcement planning on exact model-definition region geometry. NOT a complete raft design.</summary>
public static class VariableRaftRebarPlan
{
    public record RegionSteel(string RegionId,string ConcreteGrade,string SteelGrade,double FyMpa,double TopCoverM,double BottomCoverM,double DiaXM,double DiaYM,
        double MinimumClearSpacingM,double MaximumCenterSpacingM,string ReviewedGradeAndCoverEvidence);
    public record Band(string Id,string RegionId,string StripName,string Axis,string Face,double AlongFromM,double AlongToM,double TransverseFromM,double TransverseToM,int ProvidedBars,
        string ReviewedGeometryEvidence,string DevelopmentEvidence,bool ActualProvidedGeometryVerified);
    public record Demand(string BandId,string SafeCase,string LimitState,string State,double SignedMomentKnM,double AbsoluteTwistKnM,string ModelSha256,double AlongStationM,double LocalWidthM,
        bool ExactLocalResultVerified,bool IndependentLocalEquilibriumVerified,bool MeshConverged,bool EntireLocalBandEnvelopeReviewed,string Evidence);
    public record Request(PhysicalNativeDefinition.Manifest Physical,string ModelSha256,bool SolidNoOpeningsReviewed,IReadOnlyList<RegionSteel> Regions,IReadOnlyList<Band> Bands,IReadOnlyList<Demand> Demands);
    public record NativeBarPreview(string Name,string RegionId,string Axis,string Face,double X1,double Y1,double X2,double Y2,double VertOffsetM,double WidthLeftM,double WidthRightM,
        double DiameterM,int NominalBarCount,double NominalSpacingM,double ActualClearCoverM,double EffectiveDepthM,double LocalThicknessM,string SteelGrade,string Status);
    public record BandReview(string BandId,string RegionId,string StripName,string GeometryStatus,double ThicknessM,double EffectiveDepthM,double WidthM,double NominalProvidedSteelMm2,
        string? GoverningUlsCase,double? UlsMomentKnM,string? GoverningSlsCase,double? SlsMomentKnM,string FlexuralStatus,double? SectionCapacityKnM,int? SuggestedTrialCount,
        string ShearStatus,string PunchingStatus,string CrackStatus,string DetailStatus);
    public record Coverage(string RegionId,string Axis,string Face,double RegionAreaM2,double BarBandAreaM2,string Status);
    public record Result(string Status,IReadOnlyList<NativeBarPreview> NativePreview,IReadOnlyList<Coverage> Coverage,IReadOnlyList<BandReview> Bands,string OverallDesign,string Limitations);
    static bool Fin(double x)=>double.IsFinite(x);static bool Pos(double x)=>Fin(x)&&x>0;
    static bool Near(double a,double b)=>Fin(a)&&Fin(b)&&Math.Abs(a-b)<=1e-8*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
    static void Need([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool ok,string why){if(!ok)throw new ArgumentException(why);}
    static PhysicalRaftRegions.Rect Box(Band b)=>b.Axis=="X"?new(b.AlongFromM,b.AlongToM,b.TransverseFromM,b.TransverseToM):new(b.TransverseFromM,b.TransverseToM,b.AlongFromM,b.AlongToM);
    static double Intersect(PhysicalRaftRegions.Rect a,PhysicalRaftRegions.Rect b)=>Math.Max(0,Math.Min(a.X1,b.X1)-Math.Max(a.X0,b.X0))*Math.Max(0,Math.Min(a.Y1,b.Y1)-Math.Max(a.Y0,b.Y0));
    public record AutomaticRequest(PhysicalNativeDefinition.Manifest Physical,string ModelSha256,bool SolidNoOpeningsReviewed,IReadOnlyList<RegionSteel> Regions);
    public record AutomaticResult(Request ReviewedGeometryRequest,Result? Plan,IReadOnlyList<string> UnresolvedBands,string OverallDesign);
    record Tile(string RegionId,double AlongFrom,double AlongTo,double AcrossFrom,double AcrossTo);
    public static AutomaticResult Automatic(AutomaticRequest input){
        Need(input is not null&&input.SolidNoOpeningsReviewed&&input.Regions is not null,"Require reviewed solid raft geometry and per-region grades.");var p=PhysicalNativeDefinition.Prepare(input.Physical);var physical=input.Physical.Geometry;var all=physical.Pedestals.Prepend(physical.Base).ToArray();Need(input.Regions.Count==all.Length&&input.Regions.Select(x=>x.RegionId).Distinct().Count()==all.Length&&all.All(x=>input.Regions.Any(g=>g.RegionId==x.Id)),"Missing explicit region grade/cover.");
        var bands=new List<Band>();var unresolved=new List<string>();var b=physical.Base.Plan;
        foreach(var strip in p.Mesh.DesignStrips){bool x=strip.Layer=="A";var along=all.SelectMany(r=>x?new[]{r.Plan.X0,r.Plan.X1}:new[]{r.Plan.Y0,r.Plan.Y1}).Distinct().Order().ToArray();var across=all.SelectMany(r=>x?new[]{r.Plan.Y0,r.Plan.Y1}:new[]{r.Plan.X0,r.Plan.X1}).Where(v=>v>strip.BandLowerM&&v<strip.BandUpperM).Append(strip.BandLowerM).Append(strip.BandUpperM).Distinct().Order().ToArray();
            var tiles=new List<Tile>();for(int j=0;j<across.Length-1;j++){double av=(across[j]+across[j+1])/2;for(int i=0;i<along.Length-1;i++){double lv=(along[i]+along[i+1])/2;double xx=x?lv:av,yy=x?av:lv;var region=physical.Pedestals.SingleOrDefault(r=>xx>r.Plan.X0&&xx<r.Plan.X1&&yy>r.Plan.Y0&&yy<r.Plan.Y1)??physical.Base;
                if(tiles.Count>0&&tiles[^1].RegionId==region.Id&&tiles[^1].AcrossFrom==across[j]&&tiles[^1].AlongTo==along[i])tiles[^1]=tiles[^1] with{AlongTo=along[i+1]};else tiles.Add(new(region.Id,along[i],along[i+1],across[j],across[j+1]));}}
            // Merge across matching runs. Remaining changes are real region boundaries, not arbitrary fine-mesh breaks.
            var merged=new List<Tile>();foreach(var group in tiles.GroupBy(t=>(t.RegionId,t.AlongFrom,t.AlongTo))){foreach(var tile in group.OrderBy(t=>t.AcrossFrom)){if(merged.Count>0&&merged[^1].RegionId==tile.RegionId&&merged[^1].AlongFrom==tile.AlongFrom&&merged[^1].AlongTo==tile.AlongTo&&merged[^1].AcrossTo==tile.AcrossFrom)merged[^1]=merged[^1] with{AcrossTo=tile.AcrossTo};else merged.Add(tile);}}
            foreach(var tile in merged){var g=input.Regions.Single(z=>z.RegionId==tile.RegionId);double dia=x?g.DiaXM:g.DiaYM,width=tile.AcrossTo-tile.AcrossFrom;Need(Pos(dia)&&Pos(g.MaximumCenterSpacingM)&&Pos(g.MinimumClearSpacingM),"Regional spacing input invalid.");double required=Math.Max(2,Math.Ceiling(width/g.MaximumCenterSpacingM));if(required>10000||width/required-dia<g.MinimumClearSpacingM){unresolved.Add($"{tile.RegionId}/{strip.Name}: width {width:G6}m cannot fit reviewed nominal spacing; transition detailing needed.");continue;}int count=(int)required;
                foreach(string face in new[]{"Top","Bottom"}){if(bands.Count>=1000)throw new ArgumentException("Automatic plan exceeds explicit band count limit.");bands.Add(new($"RB_{bands.Count+1:0000}",tile.RegionId,strip.Name,x?"X":"Y",face,tile.AlongFrom,tile.AlongTo,tile.AcrossFrom,tile.AcrossTo,count,"Automated geometric tile and spacing trial only; no actual placement", "",false));}}
        }
        var r=new Request(input.Physical,input.ModelSha256,input.SolidNoOpeningsReviewed,input.Regions,bands,[]);return new(r,bands.Count==0?null:Prepare(r),unresolved,"NOT_CHECKED");
    }
    public static Result Prepare(Request r){
        Need(r is not null&&r.ModelSha256 is {Length:64}&&r.ModelSha256.All(Uri.IsHexDigit)&&r.SolidNoOpeningsReviewed&&r.Regions is not null&&r.Bands is not null&&r.Demands is not null&&r.Bands.Count is >0 and <=1000&&r.Regions.All(x=>x is not null)&&r.Bands.All(x=>x is not null)&&r.Demands.All(x=>x is not null),"Explicit solid reviewed geometry, exact model provenance and band rows required.");
        var p=PhysicalNativeDefinition.Prepare(r.Physical);var regionMap=p.PanelRegions.GroupBy(x=>x.RegionId).ToDictionary(g=>g.Key,g=>g.ToArray());var geom=r.Physical.Geometry;
        var regions=geom.Pedestals.Prepend(geom.Base).ToDictionary(x=>x.Id);Need(r.Regions.Count==regions.Count&&r.Regions.Select(g=>g.RegionId).Distinct().Count()==r.Regions.Count&&r.Regions.All(g=>regions.ContainsKey(g.RegionId)),"Explicit grade/cover for every physical region required.");
        var material=r.Physical.Columns.Original.Grades;
        foreach(var g in r.Regions){Need(g.ConcreteGrade==material.ConcreteGrade&&g.SteelGrade==material.ReinforcementGrade&&g.FyMpa==material.FyMpa&&!string.IsNullOrWhiteSpace(g.ReviewedGradeAndCoverEvidence)&&new[]{g.TopCoverM,g.BottomCoverM,g.DiaXM,g.DiaYM,g.MinimumClearSpacingM,g.MaximumCenterSpacingM}.All(Pos)&&g.TopCoverM>=Math.Max(.05,Math.Max(g.DiaXM,g.DiaYM))&&g.BottomCoverM>=Math.Max(.05,Math.Max(g.DiaXM,g.DiaYM)),"Region grade or cover disagrees with physical model; mixed material/steel zones not yet native qualified.");}
        var cells=p.Mesh.Panels.Select(c=>{var nodes=c.NodeIds.Select(id=>p.Mesh.Nodes.Single(n=>n.Id==id)).ToArray();return(c.Id,Region:p.PanelRegions.Single(q=>q.PanelId==c.Id).RegionId,Box:new PhysicalRaftRegions.Rect(nodes.Min(n=>n.X),nodes.Max(n=>n.X),nodes.Min(n=>n.Y),nodes.Max(n=>n.Y)));}).ToArray();
        Need(r.Bands.Select(b=>b.Id).Distinct().Count()==r.Bands.Count,"Duplicate provided bands.");var previews=new List<NativeBarPreview>();var reviews=new List<BandReview>();
        foreach(var b in r.Bands){
            Need(b is not null&&regions.ContainsKey(b.RegionId)&&!string.IsNullOrWhiteSpace(b.Id)&&b.Axis is "X" or "Y"&&b.Face is "Top" or "Bottom"&&new[]{b.AlongFromM,b.AlongToM,b.TransverseFromM,b.TransverseToM}.All(Fin)&&b.AlongToM>b.AlongFromM&&b.TransverseToM>b.TransverseFromM&&b.ProvidedBars>=2&&!string.IsNullOrWhiteSpace(b.ReviewedGeometryEvidence),"Invalid explicit band geometry.");
            var strip=p.Mesh.DesignStrips.SingleOrDefault(x=>x.Name==b.StripName);Need(strip is not null&&strip.Layer==(b.Axis=="X"?"A":"B")&&b.TransverseFromM>=strip.BandLowerM-1e-8&&b.TransverseToM<=strip.BandUpperM+1e-8,"Local band does not fit exact native strip.");
            var box=Box(b);double own=cells.Where(c=>c.Region==b.RegionId).Sum(c=>Intersect(c.Box,box)),total=cells.Sum(c=>Intersect(c.Box,box));Need(Near(own,box.Area)&&Near(total,box.Area),"Band crosses material/thickness transition, edge or hole; split and explicitly review transition details.");
            var g=r.Regions.Single(x=>x.RegionId==b.RegionId);var zone=regions[b.RegionId];double h=zone.TopM-zone.BottomM,dia=b.Axis=="X"?g.DiaXM:g.DiaYM,other=g.DiaXM;double cover=(b.Face=="Top"?g.TopCoverM:g.BottomCoverM)+(b.Axis=="Y"?other:0);double actualDepth=h-cover-dia/2;
            double topInner=g.TopCoverM+g.DiaXM+g.DiaYM/2,bottomInner=g.BottomCoverM+g.DiaXM+g.DiaYM/2;Need(h>topInner+bottomInner+g.DiaYM&&Pos(actualDepth)&&dia<=h/8,"Bar layers overlap or insufficient local thickness.");
            double width=b.TransverseToM-b.TransverseFromM,spacing=width/b.ProvidedBars;Need(spacing-dia>=g.MinimumClearSpacingM&&spacing<=g.MaximumCenterSpacingM,"Nominal provided count/spacing violates reviewed bounds.");
            double center=(b.TransverseFromM+b.TransverseToM)/2,barZ=b.Face=="Top"?zone.TopM-cover-dia/2:zone.BottomM+cover+dia/2;double offset=barZ-geom.Base.BottomM;
            previews.Add(new(b.Id,b.RegionId,b.Axis,b.Face,b.Axis=="X"?b.AlongFromM:center,b.Axis=="X"?center:b.AlongFromM,b.Axis=="X"?b.AlongToM:center,b.Axis=="X"?center:b.AlongToM,offset,width/2,width/2,dia,b.ProvidedBars,spacing,cover,actualDepth,h,g.SteelGrade,"MODEL_DEFINITION_PREVIEW_ONLY_NATIVE_NOT_VERIFIED"));
            var ds=r.Demands.Where(x=>x.BandId==b.Id).ToArray();var caseRoster=p.Loads.Cases.Select(x=>(x.SafeCase,x.LimitState)).ToHashSet();
            bool verified=ds.Length==caseRoster.Count&&ds.Select(x=>(x.SafeCase,x.LimitState)).ToHashSet().SetEquals(caseRoster)&&ds.All(x=>x.ModelSha256.Equals(r.ModelSha256,StringComparison.OrdinalIgnoreCase)&&x.State=="Concurrent Step 1"&&x.ExactLocalResultVerified&&x.IndependentLocalEquilibriumVerified&&x.MeshConverged&&x.EntireLocalBandEnvelopeReviewed&&!string.IsNullOrWhiteSpace(x.Evidence)&&Fin(x.SignedMomentKnM)&&Fin(x.AbsoluteTwistKnM)&&x.AbsoluteTwistKnM>=0&&x.AbsoluteTwistKnM<=1e-7*Math.Max(1,Math.Abs(x.SignedMomentKnM))&&Fin(x.AlongStationM)&&x.AlongStationM>=b.AlongFromM&&x.AlongStationM<=b.AlongToM&&Near(x.LocalWidthM,width));
            double Moment(Demand x)=>b.Face=="Bottom"?Math.Max(0,x.SignedMomentKnM):Math.Max(0,-x.SignedMomentKnM);var ul=verified?ds.Where(x=>x.LimitState=="ULS").MaxBy(Moment):null;var sl=verified?ds.Where(x=>x.LimitState=="SLS").MaxBy(Moment):null;
            double area=b.ProvidedBars*Math.PI*dia*dia/4*1e6;string flexure="NOT_CHECKED_LOCAL_DEMAND_OR_PROVIDED_REBAR";double? cap=null;int? suggestion=null;
            // Bounded rectangular singly reinforced IS456 section arithmetic only. No use of global shear or unreviewed twisting.
            if(ul is not null&&sl is not null&&b.ActualProvidedGeometryVerified&&!string.IsNullOrWhiteSpace(b.DevelopmentEvidence)&&g.ConcreteGrade=="M30"&&g.SteelGrade=="Fe415"){
                double dmm=actualDepth*1000,bmm=width*1000,hmm=h*1000,fyd=.87*415,asMin=.0012*bmm*hmm;
                (double? m,bool ok) Capacity(int count){double a=count*Math.PI*dia*dia/4*1e6,x=fyd*a/(.36*30*bmm);if(x>.48*dmm)return(null,false);double m=fyd*a*(dmm-.42*x)/1e6;return(m,a>=asMin&&m>=Moment(ul));}
                var actual=Capacity(b.ProvidedBars);cap=actual.m;flexure=actual.ok?"WITHIN_LOCAL_FLEXURE_SECTION_ONLY":"REVISE_LOCAL_FLEXURE_SECTION";
                int max=(int)Math.Min(10000,Math.Floor(width/(dia+g.MinimumClearSpacingM)));for(int i=2;i<=max;i++){if(width/i>g.MaximumCenterSpacingM)continue;if(Capacity(i).ok){suggestion=i;break;}}
            }
            reviews.Add(new(b.Id,b.RegionId,b.StripName,"GEOMETRY_WITHIN_SINGLE_PHYSICAL_REGION_ONLY",h,actualDepth,width,area,ul?.SafeCase,ul is null?null:Moment(ul),sl?.SafeCase,sl is null?null:Moment(sl),flexure,cap,suggestion,"NOT_CHECKED_LOCAL_SHEAR_EQUILIBRIUM_REQUIRED","NOT_CHECKED_EDGE_WALL_PAD_AND_UNBALANCED_MOMENTS","NOT_CHECKED_LOCAL_SERVICE_CRACK_INPUTS","NOT_CHECKED_TRANSITION_LAPS_ANCHORAGE_AND_INDIVIDUAL_BAR_CENTRES"));
        }
        Need(r.Demands.All(d=>r.Bands.Any(b=>b.Id==d.BandId)),"Unknown local band demand reference.");
        var coverage=new List<Coverage>();foreach(var region in regions.Keys)foreach(var axis in new[]{"X","Y"})foreach(var face in new[]{"Top","Bottom"}){
            var bands=r.Bands.Where(b=>b.RegionId==region&&b.Axis==axis&&b.Face==face).ToArray();for(int i=0;i<bands.Length;i++)for(int j=i+1;j<bands.Length;j++)Need(Intersect(Box(bands[i]),Box(bands[j]))<1e-10,"Overlap of same-face/direction provided bands unsupported.");
            double a=regionMap[region].Sum(x=>x.AreaM2),covered=bands.Sum(b=>Box(b).Area);Need(covered<=a+1e-7,"Provided band area exceeds physical region.");coverage.Add(new(region,axis,face,a,covered,Near(a,covered)?"GEOMETRY_COVERED_ONLY":"NOT_CHECKED_INCOMPLETE_REINFORCEMENT_COVERAGE"));
        }
        return new("PHYSICAL_REGION_REBAR_PLAN_ONLY",previews,coverage,reviews,"NOT_CHECKED","Local bands only. No native reinforcement write/required steel or code signoff. Multi-support variable-depth flexure arithmetic only when exact coincident local evidence, actual provided steel/development and supported grade; shear, punching, service crack and transitions separate. Holes/edge/corner design not qualified.");
    }
}
