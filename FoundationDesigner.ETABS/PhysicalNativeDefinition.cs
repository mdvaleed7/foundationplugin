using FoundationDesigner.Core.Analysis;
namespace FoundationDesigner.ETABS;
/// <summary>Bounded physical region native definition request, independently derived before any host call.</summary>
public static class PhysicalNativeDefinition
{
    public record WallInput(ReviewedWallTransfer.Source Source,double TargetSpacingM,string EtabsSourceSha256,IReadOnlyList<string> DisjointWallSourceJoints,string ReviewedSourceSeparation);
    public record Manifest(SafeAlternativeDefinition.Manifest Columns,PhysicalRaftRegions.Request Geometry,IReadOnlyList<WallInput> Walls,IReadOnlyList<EtabsObservedWall.Source>? ObservedWalls=null,C2ContourMeshWitness.Request? C2LocalWitness=null,PhysicalMeshRefinement.Request? LocalRefinement=null,LocalOneWayMeshWitness.Request? LocalOneWayWitness=null);
    public record PanelRegion(string PanelId,string RegionId,double ThicknessM,double AreaM2,double VolumeM3);
    public record WallFootprint(string WallId,PhysicalRaftRegions.Rect Plan,string Method);
    public record Definition(MultiRaftHandoff.Plan Mesh,ColumnLoadPreview.Result Loads,PhysicalRaftRegions.Plan Physical,IReadOnlyList<PanelRegion> PanelRegions,double UnitWeightKnM3,int WallRowsPerCase,IReadOnlyList<WallFootprint> WallFootprints,C2ContourMeshWitness.Report? C2LocalWitness=null,PhysicalMeshRefinement.Report? LocalRefinement=null,LocalOneWayMeshWitness.Report? LocalOneWayWitness=null);
    static bool Near(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<1e-8*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
    static void Need(bool b,string why){if(!b)throw new ArgumentException(why);}
    public static Definition Prepare(Manifest m)
    {
        var c=m.Columns;var g=c.Original.Geometry;var q=m.Geometry;var physical=PhysicalRaftRegions.Create(q);var b=q.Base;
        Need(c.Options.Method==ColumnLoadPreview.LoadMethod.PointForceAndMoment&&c.Options.Zone==ColumnLoadPreview.StiffZone.None&&c.ShearMeshLayout is null,
            "Physical thickening requires point-only column loads, NO virtual stiff zone, and no stale constant-d shear layout.");
        Need(Near(b.Plan.X0,g.CenterX-g.LengthX/2)&&Near(b.Plan.X1,g.CenterX+g.LengthX/2)&&Near(b.Plan.Y0,g.CenterY-g.WidthY/2)&&Near(b.Plan.Y1,g.CenterY+g.WidthY/2)&&
            Near(b.BottomM,g.ShellZ)&&Near(b.TopM-b.BottomM,g.Thickness)&&b.Material==c.Original.Material.Name&&Near(q.TargetMeshM,g.TargetPanel)&&Near(q.NominalStripWidthM,g.NominalBandWidthM)&&
            q.SelfWeightAlreadyInSource&&c.Original.SelfWeightTreatment=="IncludedInSuppliedActions","Require exact common-bottom datum, physical region/column geometry/material and reviewed selfweight already included; explicit weight factors not yet qualified.");
        Need(m.Walls is not null&&m.Walls.Count<=40&&m.Walls.All(w=>w is not null&&w.Source is not null&&w.EtabsSourceSha256==c.Original.Source.Catalog.ModelSha256&&w.DisjointWallSourceJoints is {Count:>0}&&
            w.DisjointWallSourceJoints.All(x=>!string.IsNullOrWhiteSpace(x)&&!c.Original.Source.Joints.Any(j=>j.JointId==x))&&w.DisjointWallSourceJoints.Distinct().Count()==w.DisjointWallSourceJoints.Count&&
            !string.IsNullOrWhiteSpace(w.ReviewedSourceSeparation)),"Wall transfer must carry exact matching ETABS provenance and disjoint source joints; never duplicate column load.");
        var walls=m.Walls!.Select(w=>(w,outp:ReviewedWallTransfer.Create(w.Source,w.TargetSpacingM))).ToArray();
        Need(walls.All(x=>x.outp.VerticalOnlyEligible),"Lateral/torsional wall path unsupported; signed components retained in offline wall preview only.");
        var initial=SafeAlternativeDefinition.Prepare(c);var caseNames=initial.Loads.Cases.Select(x=>(x.SourceCase,x.LimitState)).ToHashSet();
        foreach(var group in walls.GroupBy(x=>x.w.Source.WallId)){
            Need(group.Select(x=>(x.w.Source.Case,x.w.Source.Classification)).ToHashSet().SetEquals(caseNames)&&group.Count()==caseNames.Count,"Every wall must have exact ULS/SLS roster, no duplicates.");var f=group.First().w;
            Need(group.All(x=>x.w.Source.FromM==f.Source.FromM&&x.w.Source.ToM==f.Source.ToM&&x.w.Source.FootprintWidthM==f.Source.FootprintWidthM&&x.w.TargetSpacingM==f.TargetSpacingM&&x.w.DisjointWallSourceJoints.SequenceEqual(f.DisjointWallSourceJoints)),"Wall geometry/source joints changed across cases.");
        }
        var groups=walls.GroupBy(x=>x.w.Source.WallId).Select(x=>x.First().w).ToArray();
        Need(groups.SelectMany(x=>x.DisjointWallSourceJoints).Distinct().Count()==groups.Sum(x=>x.DisjointWallSourceJoints.Count),"Wall source joints shared between wall groups.");
        // Explicit straight axis-aligned physical wall footprint wholly inside one pedestal or base region; no unsupported crossing edge.
        var wallFootprints=new List<WallFootprint>();foreach(var w in groups){var s=w.Source;bool alongX=Near(s.FromM.Y,s.ToM.Y)&&!Near(s.FromM.X,s.ToM.X);bool alongY=Near(s.FromM.X,s.ToM.X)&&!Near(s.FromM.Y,s.ToM.Y);Need(alongX||alongY,"Native wall preview requires axis-aligned straight wall footprint.");var r=new PhysicalRaftRegions.Rect(Math.Min(s.FromM.X,s.ToM.X)-(alongY?s.FootprintWidthM/2:0),Math.Max(s.FromM.X,s.ToM.X)+(alongY?s.FootprintWidthM/2:0),Math.Min(s.FromM.Y,s.ToM.Y)-(alongX?s.FootprintWidthM/2:0),Math.Max(s.FromM.Y,s.ToM.Y)+(alongX?s.FootprintWidthM/2:0));Need(r.X0>b.Plan.X0&&r.X1<b.Plan.X1&&r.Y0>b.Plan.Y0&&r.Y1<b.Plan.Y1,"Wall footprint crosses raft edge.");wallFootprints.Add(new(s.WallId,r,"Reviewed equivalent"));}
        var observed=m.ObservedWalls??Array.Empty<EtabsObservedWall.Source>();Need(observed.Count<=20&&observed.All(w=>w is not null&&w.EtabsSourceSha256==c.Original.Source.Catalog.ModelSha256&&w.Model==c.Original.Source.Catalog.Model),"Observed wall source hash/model mismatch.");
        var actual=observed.Select(w=>(w,cases:EtabsObservedWall.Prepare(w))).ToArray();
        var allIds=groups.Select(g=>g.Source.WallId).Concat(observed.Select(w=>w.Geometry.Area)).ToArray();Need(allIds.Distinct().Count()==allIds.Length,"Duplicate wall identity.");
        var allJoints=groups.SelectMany(g=>g.DisjointWallSourceJoints).Concat(observed.SelectMany(w=>w.Geometry.BottomJoints.Select(j=>j.JointId))).ToArray();Need(allJoints.Distinct().Count()==allJoints.Length&&allJoints.All(id=>!c.Original.Source.Joints.Any(j=>j.JointId==id)),"Observed wall joint overlaps another wall/column source.");
        foreach(var w in actual){Need(w.cases.Select(x=>(x.Case,x.Classification)).ToHashSet().SetEquals(caseNames)&&w.cases.Count==caseNames.Count,"Observed wall ULS/SLS roster mismatch.");var reqs=EtabsExplicitAssignments.Build(c.Original.Source.Catalog,w.w.Reactions.Reactions.Select(x=>x.SourceDefinition).Distinct().Select(x=>new EtabsCombinationAssignment(x.Name,x.Classification)).ToArray());Need(w.w.Reactions.Reactions.All(x=>reqs.Contains(x.SourceDefinition)),"Observed wall case not qualified in exact catalog.");
            var j=w.w.Geometry.BottomJoints;bool x=Near(j[0].GlobalYM,j[1].GlobalYM)&&!Near(j[0].GlobalXM,j[1].GlobalXM);bool y=Near(j[0].GlobalXM,j[1].GlobalXM)&&!Near(j[0].GlobalYM,j[1].GlobalYM);double half=w.w.Geometry.WidthM/2;Need((x||y)&&Math.Min(j[0].GlobalXM,j[1].GlobalXM)-(y?half:0)>b.Plan.X0&&Math.Max(j[0].GlobalXM,j[1].GlobalXM)+(y?half:0)<b.Plan.X1&&Math.Min(j[0].GlobalYM,j[1].GlobalYM)-(x?half:0)>b.Plan.Y0&&Math.Max(j[0].GlobalYM,j[1].GlobalYM)+(x?half:0)<b.Plan.Y1,"Observed wall footprint outside raft or oblique.");wallFootprints.Add(new(w.w.Geometry.Area,new(Math.Min(j[0].GlobalXM,j[1].GlobalXM)-(y?half:0),Math.Max(j[0].GlobalXM,j[1].GlobalXM)+(y?half:0),Math.Min(j[0].GlobalYM,j[1].GlobalYM)-(x?half:0),Math.Max(j[0].GlobalYM,j[1].GlobalYM)+(x?half:0)),"Observed exclusive joint transfer"));
            Need(w.cases.SelectMany(x=>x.Loads).All(x=>Math.Abs(x.ForceKn.X)<=1e-10&&Math.Abs(x.ForceKn.Y)<=1e-10&&Math.Abs(x.MomentKnM.Z)<=1e-10),"Observed wall lateral/torsional path unsupported.");}
        bool Overlap(PhysicalRaftRegions.Rect a,PhysicalRaftRegions.Rect b)=>a.X0<b.X1&&b.X0<a.X1&&a.Y0<b.Y1&&b.Y0<a.Y1;for(int i=0;i<wallFootprints.Count;i++){for(int j=i+1;j<wallFootprints.Count;j++)Need(!Overlap(wallFootprints[i].Plan,wallFootprints[j].Plan),"Overlapping wall footprints unsupported.");foreach(var f in initial.Loads.Footprints)Need(!Overlap(wallFootprints[i].Plan,new(f.X-f.LengthX/2,f.X+f.LengthX/2,f.Y-f.WidthY/2,f.Y+f.WidthY/2)),"Wall-column footprint overlap unsupported.");}
        var points=walls.SelectMany(w=>w.outp.Loads).Concat(actual.SelectMany(w=>w.cases.SelectMany(x=>x.Loads))).Select(x=>x.PositionM).ToArray();
        var sx=q.Pedestals.SelectMany(p=>new[]{p.Plan.X0,p.Plan.X1}).Concat(points.Select(x=>x.X)).Concat(wallFootprints.SelectMany(w=>new[]{w.Plan.X0,w.Plan.X1})).Distinct().Where(x=>x>b.Plan.X0&&x<b.Plan.X1).Order().ToArray();
        var sy=q.Pedestals.SelectMany(p=>new[]{p.Plan.Y0,p.Plan.Y1}).Concat(points.Select(x=>x.Y)).Concat(wallFootprints.SelectMany(w=>new[]{w.Plan.Y0,w.Plan.Y1})).Distinct().Where(y=>y>b.Plan.Y0&&y<b.Plan.Y1).Order().ToArray();
        var stations=new MultiRaftHandoff.MeshStations(sx,sy);var alt=ColumnLoadPreview.Create(c.Original,c.Observed,c.Options,stations);var mesh=MultiRaftHandoff.Create(alt.Request,stations);
        Need(new[]{m.C2LocalWitness is not null,m.LocalRefinement is not null,m.LocalOneWayWitness is not null}.Count(x=>x)<=1,"Select either the exact diagnostic witness or generic refinement, not both.");
        C2ContourMeshWitness.Report? witnessReport=null;PhysicalMeshRefinement.Report? refinementReport=null;LocalOneWayMeshWitness.Report? localOneWayReport=null;
        if(m.C2LocalWitness is not null){
            var witness=C2ContourMeshWitness.Prepare(mesh,m.C2LocalWitness);
            Need(sx.All(witness.Stations.X.Contains)&&sy.All(witness.Stations.Y.Contains),"C2 tensor witness lost required physical/wall lines.");
            alt=ColumnLoadPreview.Create(c.Original,c.Observed,c.Options,witness.Stations);
            mesh=MultiRaftHandoff.Create(alt.Request,witness.Stations);
            witnessReport=witness.Summary;
        }
        if(m.LocalRefinement is not null){
            var refined=PhysicalMeshRefinement.Prepare(mesh,m.LocalRefinement);
            Need(sx.All(refined.Stations.X.Contains)&&sy.All(refined.Stations.Y.Contains),"Local mesh lost physical/load stations.");
            alt=ColumnLoadPreview.Create(c.Original,c.Observed,c.Options,refined.Stations);
            mesh=MultiRaftHandoff.Create(alt.Request,refined.Stations);
            refinementReport=refined.Summary;
        }
        if(m.LocalOneWayWitness is not null){var local=LocalOneWayMeshWitness.Prepare(mesh,q,wallFootprints,sx,sy,m.LocalOneWayWitness);alt=ColumnLoadPreview.Create(c.Original,c.Observed,c.Options,local.Stations);mesh=MultiRaftHandoff.Create(alt.Request,local.Stations);localOneWayReport=local.Summary;}
        var regions=new List<PanelRegion>();foreach(var p in mesh.Panels){var nodes=p.NodeIds.Select(id=>mesh.Nodes.Single(n=>n.Id==id)).ToArray();var x0=nodes.Min(x=>x.X);var x1=nodes.Max(x=>x.X);var y0=nodes.Min(x=>x.Y);var y1=nodes.Max(x=>x.Y);var r=q.Pedestals.SingleOrDefault(p=>x0>=p.Plan.X0&&x1<=p.Plan.X1&&y0>=p.Plan.Y0&&y1<=p.Plan.Y1)??b;var t=r.TopM-r.BottomM;regions.Add(new(p.Id,r.Id,t,p.AreaM2,t*p.AreaM2));}
        Need(Near(regions.Sum(r=>r.VolumeM3),physical.VolumeM3)&&Near(regions.Sum(r=>r.AreaM2),physical.AreaM2),"Native partition volume/area mismatch.");
        foreach(var r in q.Pedestals)Need(Near(regions.Where(p=>p.RegionId==r.Id).Sum(p=>p.AreaM2),r.Plan.Area),"Physical region footprint mismatch.");
        var nativeCases=new List<ColumnLoadPreview.LoadCase>();var nativeMeshCases=new List<MultiRaftHandoff.Case>();
        foreach(var load in alt.Cases){var all=load.PointLoads.ToList();double down=load.DownKn,mx=load.MxKnM,my=load.MyKnM;var original=mesh.Cases.Single(x=>x.SafeCase==load.SafeCase);
            var exactLoads=walls.Where(w=>w.w.Source.Case==load.SourceCase&&w.w.Source.Classification==load.LimitState).Select(w=>(wallId:w.w.Source.WallId,loads:w.outp.Loads)).Concat(actual.Select(w=>(wallId:w.w.Geometry.Area,loads:w.cases.Single(x=>x.Case==load.SourceCase&&x.Classification==load.LimitState).Loads)));
            foreach(var w in exactLoads){
                foreach(var row in w.loads){var node=mesh.Nodes.Single(n=>Near(n.X,row.PositionM.X)&&Near(n.Y,row.PositionM.Y));Need(!all.Any(x=>x.NodeId==node.Id),"Wall and column/wall loads share a native node; merge not qualified.");var mat=row.MomentKnM+ReviewedWallTransfer.V.Cross(row.PositionM-new ReviewedWallTransfer.V(node.X,node.Y,node.Z),row.ForceKn);Need(Math.Abs(row.ForceKn.X)<=1e-10&&Math.Abs(row.ForceKn.Y)<=1e-10&&Math.Abs(mat.Z)<=1e-10,"Vertical-only point mapping invalid.");all.Add(new(w.wallId,node.Id,node.X,node.Y,row.ForceKn.Z,mat.X,mat.Y,0,0,true));down-=row.ForceKn.Z;mx+=mat.X+(node.Y-g.CenterY)*row.ForceKn.Z;my+=mat.Y-(node.X-g.CenterX)*row.ForceKn.Z;}
            }
            nativeCases.Add(load with{PointLoads=all,DownKn=down,MxKnM=mx,MyKnM=my});double avg=down/(g.LengthX*g.WidthY),delta=6*Math.Abs(mx)/(g.LengthX*g.WidthY*g.WidthY)+6*Math.Abs(my)/(g.WidthY*g.LengthX*g.LengthX);nativeMeshCases.Add(original with{VerticalDownKn=down,MxKnM=mx,MyKnM=my,RigidQMinKpa=avg-delta,RigidQMaxKpa=avg+delta,SlsScreen="NOT_CHECKED_PHYSICAL_AND_WALL"});
        }
        var result=new Definition(mesh with{Cases=nativeMeshCases},alt with{Cases=nativeCases,Status="PHYSICAL_NATIVE_DEFINITION_ONLY"},physical,regions,b.UnitWeightKnM3,nativeCases[0].PointLoads.Count(x=>x.IsWallTransfer),wallFootprints,witnessReport,refinementReport,localOneWayReport);
        if(witnessReport is not null)C2ContourMeshWitness.VerifyPhysicalParity(Prepare(m with{C2LocalWitness=null}),result,witnessReport);
        if(refinementReport is not null)C2ContourMeshWitness.VerifyPhysicalParity(Prepare(m with{LocalRefinement=null}),result,refinementReport.PlannedPanels);
        if(localOneWayReport is not null)C2ContourMeshWitness.VerifyPhysicalParity(Prepare(m with{LocalOneWayWitness=null}),result,localOneWayReport.PlannedPanels);
        return result;
    }
}
