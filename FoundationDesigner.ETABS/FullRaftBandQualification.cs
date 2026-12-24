namespace FoundationDesigner.ETABS;

/// <summary>Audits the proposed rectangular band roster; no right to infer actual steel or local demand from the plan.</summary>
public static class FullRaftBandQualification
{
    public sealed record EndReview(string BandId,string RegionId,string Axis,string Face,string Start,string End,double NominalClearSpacingM,string SpacingStatus,string AnchorageStatus,string NativeProvidedStatus);
    public sealed record CoverageReview(string RegionId,string Axis,string Face,double PhysicalAreaM2,double BandEnvelopeAreaM2,double UncoveredAreaM2,int Bands,int EndHolds,string EnvelopeStatus,string ActualCoverageStatus);
    public sealed record RequiredEvidence(string Check,string Status,string AcceptOnly);
    public sealed record Report(string Status,int PlannedBands,int BandsWithEndHolds,int PlannedEndHolds,CoverageReview[] Coverage,EndReview[] Bands,RequiredEvidence[] DemandGates,string OverallDesign);
    readonly record struct Rect(double X0,double Y0,double X1,double Y1)
    {
        public double Area=>(X1-X0)*(Y1-Y0);
        public double Intersection(Rect b)=>Math.Max(0,Math.Min(X1,b.X1)-Math.Max(X0,b.X0))*Math.Max(0,Math.Min(Y1,b.Y1)-Math.Max(Y0,b.Y0));
    }

    public static Report Evaluate(VariableRaftRebarPlan.Request reviewed,double minimumEndSetbackM)
    {
        if(!double.IsFinite(minimumEndSetbackM)||minimumEndSetbackM<=0||minimumEndSetbackM>=1)throw new ArgumentOutOfRangeException(nameof(minimumEndSetbackM),"Explicit reviewed diagnostic end setback is required.");
        var plan=VariableRaftRebarPlan.Prepare(reviewed);
        var model=PhysicalNativeDefinition.Prepare(reviewed.Physical);
        var nodes=model.Mesh.Nodes.ToDictionary(x=>x.Id);
        var regions=model.PanelRegions.ToDictionary(x=>x.PanelId,x=>x.RegionId);
        var cells=model.Mesh.Panels.Select(p=>{
            var a=p.NodeIds.Select(id=>nodes[id]).ToArray();
            return (Region:regions[p.Id],Bounds:new Rect(a.Min(n=>n.X),a.Min(n=>n.Y),a.Max(n=>n.X),a.Max(n=>n.Y)));
        }).ToArray();
        var previews=plan.NativePreview.ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var bands=reviewed.Bands.Select(b=>{
            var bar=previews[b.Id];
            var rules=reviewed.Regions.Single(r=>r.RegionId==b.RegionId);
            Rect Extension(double a,double z)=>b.Axis=="X"?new(a,b.TransverseFromM,z,b.TransverseToM):new(b.TransverseFromM,a,b.TransverseToM,z);
            string End(Rect e){
                double same=0,other=0;
                foreach(var c in cells){
                    double common=e.Intersection(c.Bounds);
                    if(c.Region==b.RegionId)same+=common;else other+=common;
                }
                double tolerance=Math.Max(1e-10,1e-8*e.Area);
                if(same+other>e.Area+tolerance)return "NOT_CHECKED_INVALID_GEOMETRIC_PARTITION";
                bool transition=other>tolerance, edge=same+other<e.Area-tolerance;
                if(transition&&edge)return "NOT_CHECKED_TRANSITION_AND_EXTERIOR";
                if(transition)return "NOT_CHECKED_THICKNESS_TRANSITION_AT_END";
                if(edge)return "NOT_CHECKED_EXTERIOR_END_SETBACK";
                return same>=e.Area-tolerance?"WITHIN_REVIEWED_GEOMETRIC_SETBACK_ONLY":"NOT_CHECKED_END_GEOMETRY";
            }
            double clear=bar.NominalSpacingM-bar.DiameterM;
            return new EndReview(b.Id,b.RegionId,b.Axis,b.Face,End(Extension(b.AlongFromM-minimumEndSetbackM,b.AlongFromM)),End(Extension(b.AlongToM,b.AlongToM+minimumEndSetbackM)),clear,
                clear>=rules.MinimumClearSpacingM&&bar.NominalSpacingM<=rules.MaximumCenterSpacingM?"NOMINAL_SPACING_ONLY":"NOT_CHECKED_SPACING_OUTSIDE_REVIEWED_LIMITS",
                "NOT_CHECKED_DEVELOPMENT_LAP_CURTAILMENT_AND_ACTUAL_BAR_CENTRES","NOT_CHECKED_NATIVE_PROVIDED_ROSTER");
        }).ToArray();
        static bool Hold(string a)=>a.StartsWith("NOT_CHECKED",StringComparison.Ordinal);
        var coverage=plan.Coverage.Select(c=>{
            var set=bands.Where(x=>x.RegionId==c.RegionId&&x.Axis==c.Axis&&x.Face==c.Face).ToArray();
            return new CoverageReview(c.RegionId,c.Axis,c.Face,c.RegionAreaM2,c.BarBandAreaM2,Math.Max(0,c.RegionAreaM2-c.BarBandAreaM2),set.Length,set.Count(x=>Hold(x.Start)||Hold(x.End)),c.Status,"NOT_CHECKED_ACTUAL_REGION_FACE_DIRECTION_COVERAGE");
        }).ToArray();
        return new("PLANNING_ROSTER_AUDIT_ONLY",bands.Length,bands.Count(x=>Hold(x.Start)||Hold(x.End)),bands.Sum(x=>(Hold(x.Start)?1:0)+(Hold(x.End)?1:0)),coverage,bands,
            [
                new("OneWayShear","NOT_CHECKED","Concurrent signed case/step demand on a reviewed finite band at face+d, both side fluxes and closed equilibrium; independent mesh convergence with predeclared limits."),
                new("Punching","NOT_CHECKED","As-solved concurrent ULS forces and moments, actual column footprint/rotation, native perimeter/depth/ratio readback, independently integrate enclosed soil relief; separate wall and each valid drop edge, no uniform d at a transition."),
                new("ServiceCrack","NOT_CHECKED","Concurrent SLS moment/axial state and independently reviewed actual bar locations/count/spacing/cover, local section and governing exposure limit; no substitution of generic stress or default reinforcement."),
                new("Anchorage","NOT_CHECKED","Independent exact bar-end, bend, development, lap, cover and congestion detailing through or across each physical transition.")
            ],"NOT_CHECKED");
    }
}
