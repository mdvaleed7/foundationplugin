namespace FoundationDesigner.ETABS;

/// <summary>Independent, orthogonal native provided-bar inventory and containment check. Not SAFE design-strip mapping.</summary>
public static class NativeRegionRebarReview
{
    public sealed record Region(string Id,double X0Mm,double Y0Mm,double X1Mm,double Y1Mm,double DatumMm,double BottomFromDatumMm,double TopFromDatumMm,string DatumEvidence);
    public sealed record Material(string Name,double FyMpa,double FuMpa);
    public sealed record Bar(string Name,string RegionId,string Axis,string Face,string ExpectedStripLayer,
        double X1Mm,double Y1Mm,double X2Mm,double Y2Mm,double WidthLeftMm,double WidthRightMm,double OffsetMm,
        double DiameterMm,int Count,double ReportedSpacingMm,string MaterialName,double MinimumCoverMm,string? OtherIntentEvidence=null);
    public sealed record NativeBar(string Name,double X1Mm,double Y1Mm,double X2Mm,double Y2Mm,double WidthLeftMm,
        double WidthRightMm,double OffsetMm,double DiameterMm,int Count,double ReportedSpacingMm,string CountMode,string MaterialName,string Layer,double CatalogAreaMm2);
    public sealed record Request(string EvidenceId,Region[] Regions,Bar[] ReviewedBars,Material[] ReviewedMaterials);
    public sealed record Evidence(string EvidenceId,string Units,Region[] ActualRegions,NativeBar[] ActualBars,Material[] ActualMaterials);
    public sealed record VerifiedBar(string Name,string RegionId,string Axis,string Face,double CentreZMm,double FaceCoverMm,
        double PlanEdgeClearanceMm,double LongitudinalEndClearanceMm,double NominalBandAreaMm2,int Count,double ReportedSpacingMm,
        string ExpectedLayer,string NativeLayer,string NativeLayerLabelStatus);
    public sealed record Report(string Status,string NativeStripMapping,string StructuralDesign,string Coverage,VerifiedBar[] Bars,SafeProvidedRebarLayerGate.Report LayerReadback);
    const double Tol=1e-6;
    static void Need(bool b,string message){if(!b)throw new InvalidOperationException(message);}
    static bool Fin(params double[] d)=>d.All(double.IsFinite);
    static bool Near(double a,double b)=>Fin(a,b)&&Math.Abs(a-b)<=Tol;
    static Dictionary<string,T> Unique<T>(IEnumerable<T> rows,Func<T,string> key)
    {
        var result=new Dictionary<string,T>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in rows){string id=key(row);Need(!string.IsNullOrWhiteSpace(id)&&result.TryAdd(id,row),"Missing or duplicate native/reviewed identity: "+id);}
        return result;
    }

    public static Report Verify(Request q,Evidence e)
    {
        Need(!string.IsNullOrWhiteSpace(q.EvidenceId)&&e.EvidenceId==q.EvidenceId&&e.Units=="N,mm,C","Unreviewed evidence identity or unsupported unit context.");
        var zones=Unique(q.Regions,r=>r.Id);var plan=Unique(q.ReviewedBars,b=>b.Name);var actual=Unique(e.ActualBars,b=>b.Name);
        var nativeZones=Unique(e.ActualRegions,r=>r.Id);
        Need(zones.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(nativeZones.Keys),"Missing or unexpected independently evidenced physical region.");
        var grades=Unique(q.ReviewedMaterials,m=>m.Name);var observed=Unique(e.ActualMaterials,m=>m.Name);
        Need(zones.Count>0&&plan.Count>0&&plan.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(actual.Keys),"Missing, extraneous or differently identified native bars.");
        foreach(var z in zones.Values)
            Need(Fin(z.X0Mm,z.Y0Mm,z.X1Mm,z.Y1Mm,z.DatumMm,z.BottomFromDatumMm,z.TopFromDatumMm)&&z.X1Mm>z.X0Mm&&z.Y1Mm>z.Y0Mm&&z.TopFromDatumMm>z.BottomFromDatumMm&&!string.IsNullOrWhiteSpace(z.DatumEvidence),"Unverified rectangular physical region or slab datum.");
        foreach(var z in zones.Values){
            var nz=nativeZones[z.Id];
            Need(!string.IsNullOrWhiteSpace(nz.DatumEvidence)&&Near(z.X0Mm,nz.X0Mm)&&Near(z.Y0Mm,nz.Y0Mm)&&Near(z.X1Mm,nz.X1Mm)&&Near(z.Y1Mm,nz.Y1Mm)&&Near(z.DatumMm,nz.DatumMm)&&Near(z.BottomFromDatumMm,nz.BottomFromDatumMm)&&Near(z.TopFromDatumMm,nz.TopFromDatumMm),"Native physical region bounds/datum do not match review.");
        }
        var regionList=zones.Values.ToArray();
        for(int i=0;i<regionList.Length;i++)for(int j=i+1;j<regionList.Length;j++){
            var x=regionList[i];var y=regionList[j];
            Need(Math.Max(x.X0Mm,y.X0Mm)>=Math.Min(x.X1Mm,y.X1Mm)||Math.Max(x.Y0Mm,y.Y0Mm)>=Math.Min(x.Y1Mm,y.Y1Mm),"Overlapping physical regions are outside scope.");
        }
        var verified=new List<VerifiedBar>();
        var envelopes=new List<(string Region,string Axis,string Face,double Z,double XMin,double XMax,double YMin,double YMax)>();
        foreach(var b in q.ReviewedBars)
        {
            var n=actual[b.Name];var r=zones.GetValueOrDefault(b.RegionId)??throw new InvalidOperationException("Unreviewed region: "+b.RegionId);
            Need(b.Axis is "X" or "Y"&&b.Face is "Top" or "Bottom"&&(b.ExpectedStripLayer is "A" or "B"||(b.ExpectedStripLayer=="Other"&&!string.IsNullOrWhiteSpace(b.OtherIntentEvidence)))&&n.Layer is "A" or "B" or "Other","Unrecognized bar orientation, face or native layer.");
            Need(n.CountMode=="Total Bars"&&b.Count==n.Count&&n.Count>0&&n.MaterialName==b.MaterialName&&
                Near(n.X1Mm,b.X1Mm)&&Near(n.Y1Mm,b.Y1Mm)&&Near(n.X2Mm,b.X2Mm)&&Near(n.Y2Mm,b.Y2Mm)&&Near(n.WidthLeftMm,b.WidthLeftMm)&&Near(n.WidthRightMm,b.WidthRightMm)&&Near(n.OffsetMm,b.OffsetMm)&&Near(n.DiameterMm,b.DiameterMm)&&Near(n.ReportedSpacingMm,b.ReportedSpacingMm),"Native geometry, count, grade, or spacing differs from the reviewed bar: "+b.Name);
            Need(n.DiameterMm>0&&n.WidthLeftMm>0&&n.WidthRightMm>0&&n.ReportedSpacingMm>n.DiameterMm&&FinitePositive(b.MinimumCoverMm),"Invalid reviewed bar dimensions, spacing or cover.");
            var wanted=grades.GetValueOrDefault(b.MaterialName)??throw new InvalidOperationException("Missing reviewed rebar grade.");
            var found=observed.GetValueOrDefault(n.MaterialName)??throw new InvalidOperationException("Missing native numerical rebar material.");
            Need(wanted.Name==found.Name&&wanted.FyMpa is 415 or 500&&Near(wanted.FyMpa,found.FyMpa)&&Near(wanted.FuMpa,found.FuMpa)&&found.FuMpa>=found.FyMpa,"Native numerical Fy/Fu does not match reviewed grade.");
            double dx=n.X2Mm-n.X1Mm,dy=n.Y2Mm-n.Y1Mm;
            bool isX=Math.Abs(dx)>Tol&&Math.Abs(dy)<=Tol,isY=Math.Abs(dy)>Tol&&Math.Abs(dx)<=Tol;
            Need((isX||isY)&&(isX?"X":"Y")==b.Axis,"Only exact, reviewed orthogonal direction is supported.");
            double xmin=Math.Min(n.X1Mm,n.X2Mm),xmax=Math.Max(n.X1Mm,n.X2Mm),ymin=Math.Min(n.Y1Mm,n.Y2Mm),ymax=Math.Max(n.Y1Mm,n.Y2Mm);
            Need(FinitePositive(n.CatalogAreaMm2)&&Math.Abs(n.CatalogAreaMm2-Math.PI*n.DiameterMm*n.DiameterMm/4)<=0.01*Math.PI*n.DiameterMm*n.DiameterMm/4,"Native bar catalog area is not compatible with its diameter.");
            // The widths describe a band envelope, not certified individual bar locations.
            if(isX){ymin-=dx>0?n.WidthRightMm:n.WidthLeftMm;ymax+=dx>0?n.WidthLeftMm:n.WidthRightMm;}
            else{xmin-=dy>0?n.WidthLeftMm:n.WidthRightMm;xmax+=dy>0?n.WidthRightMm:n.WidthLeftMm;}
            double radius=n.DiameterMm/2;
            double xClear=Math.Min(xmin-r.X0Mm,r.X1Mm-xmax),yClear=Math.Min(ymin-r.Y0Mm,r.Y1Mm-ymax);
            double end=isX?xClear:yClear; // Flat bar ends lie on the specified endpoint planes.
            double side=(isX?yClear:xClear)-radius;
            double centre=r.DatumMm+n.OffsetMm;
            double bottom=centre-(r.DatumMm+r.BottomFromDatumMm)-radius,top=r.DatumMm+r.TopFromDatumMm-centre-radius;
            double cover=b.Face=="Top"?top:bottom,offFace=b.Face=="Top"?bottom:top;
            Need(Fin(centre,end,side,top,bottom,cover)&&cover<=offFace+Tol&&end>=b.MinimumCoverMm-Tol&&side>=b.MinimumCoverMm-Tol&&cover>=b.MinimumCoverMm-Tol&&offFace>=b.MinimumCoverMm-Tol,"Envelope/cover fails the reviewed physical region (transition or unsupported placement): "+b.Name);
            Need(!envelopes.Any(x=>x.Region==r.Id&&x.Axis==b.Axis&&Near(x.Z,centre)&&Math.Max(x.XMin,xmin)<Math.Min(x.XMax,xmax)-Tol&&Math.Max(x.YMin,ymin)<Math.Min(x.YMax,ymax)-Tol),"Duplicate or overlapping same-direction/same-layer reinforcement envelopes are outside scope.");
            envelopes.Add((r.Id,b.Axis,b.Face,centre,xmin,xmax,ymin,ymax));
            // Count/width consistency checks native reported convention; it is not a physical bar-by-bar coordinate readback.
            Need(Near(n.ReportedSpacingMm,(n.WidthLeftMm+n.WidthRightMm)/n.Count),"Unexpected native reported count/width spacing convention: "+b.Name);
            verified.Add(new(n.Name,r.Id,b.Axis,b.Face,centre,cover,side,end,n.CatalogAreaMm2*n.Count,n.Count,n.ReportedSpacingMm,
                b.ExpectedStripLayer,n.Layer,n.Layer==b.ExpectedStripLayer?(n.Layer=="Other"?"INTENTIONAL_OTHER_LABEL_MATCHES_NOT_DESIGN_CREDIT":"NATIVE_LABEL_MATCHES_NOT_DESIGN_CREDIT"):"NATIVE_LABEL_MISMATCH"));
        }
        var layer=SafeProvidedRebarLayerGate.Assess(q.EvidenceId,q.ReviewedBars.Select(b=>new SafeProvidedRebarLayerGate.Intended(b.Name,b.ExpectedStripLayer,b.OtherIntentEvidence)).ToArray(),
            new(e.EvidenceId,e.ActualBars.Select(b=>new SafeProvidedRebarLayerGate.Observed(b.Name,b.Layer)).ToArray()));
        return new("VERIFIED_GEOMETRY",layer.NativeStripMapping,"NOT_CHECKED","EXACT_REVIEWED_OBJECT_ROSTER_ONLY_NOT_FULL_RAFT",verified.ToArray(),layer);
    }
    static bool FinitePositive(double n)=>double.IsFinite(n)&&n>0;
}
