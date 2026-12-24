namespace FoundationDesigner.ETABS;

/// <summary>Reviewed column mapping and mutually exclusive load paths; point/stiff mode is preview only.</summary>
public static class ColumnLoadPreview
{
    public enum LoadMethod { SignedFinitePatch, PointForceAndMoment }
    public enum StiffZone { None, NativeStiffAreaPendingQualification }
    public record ColumnRead(string Joint,string Frame,string Section,string Material,double CenterX,double CenterY,double CenterZ,
        double OppositeX,double OppositeY,double OppositeZ,double T3M,double T2M,double[] Axes,string Status,string Reason);
    public record ColumnSource(string SourceModelSha256,IReadOnlyList<ColumnRead> Columns);
    public record Selection(string Joint,string DimensionBasis,double ManualX,double ManualY,string ReviewedGeometryEvidence);
    public record Options(LoadMethod Method,StiffZone Zone,IReadOnlyList<Selection> Footprints,string ReviewedTransferEvidence);
    public record Footprint(string Joint,string Basis,string Frame,string Section,double X,double Y,double LengthX,double WidthY,string Evidence);
    public record PointLoad(string Joint,string NodeId,double X,double Y,double FzKn,double MxKnM,double MyKnM,double PunchingDimensionX,double PunchingDimensionY,bool IsWallTransfer=false);
    public record LoadCase(string SourceCase,string LimitState,string SafeCase,double Factor,IReadOnlyList<PointLoad> PointLoads,
        IReadOnlyList<MultiRaftHandoff.PanelPressure> PanelPressures,double DownKn,double MxKnM,double MyKnM);
    public record Result(MultiRaftHandoff.Request Request,Options Options,IReadOnlyList<Footprint> Footprints,
        IReadOnlyList<MultiRaftHandoff.Panel> StiffZonePanels,IReadOnlyList<LoadCase> Cases,bool ExistingFinitePatchGeneratorEligible,string Status);

    /// <summary>ETABS24 frame transform observed on known vertical columns: vendor values are global components
    /// by rows, local axes by columns. Normalize to row-vector local-axis convention before mapping dimensions.</summary>
    public static double[] NormalizeVendorFrameMatrix(double[] raw)
    {
        if(raw is not {Length:9}||raw.Any(v=>!double.IsFinite(v)))throw new ArgumentException("Invalid frame transformation.");
        return [raw[0],raw[3],raw[6],raw[1],raw[4],raw[7],raw[2],raw[5],raw[8]];
    }
    public static (double X,double Y) Dimensions(ColumnRead c)
    {
        if(c.Status!="OBSERVED_RECTANGULAR_COLUMN"||string.IsNullOrWhiteSpace(c.Frame)||string.IsNullOrWhiteSpace(c.Section)||string.IsNullOrWhiteSpace(c.Material)||
           !Finite(c.CenterX,c.CenterY,c.CenterZ,c.OppositeX,c.OppositeY,c.OppositeZ,c.T3M,c.T2M)||c.T3M<=0||c.T2M<=0||
           Math.Abs(c.CenterX-c.OppositeX)>1e-7||Math.Abs(c.CenterY-c.OppositeY)>1e-7||c.OppositeZ<=c.CenterZ||
           c.Axes is not {Length:9}||c.Axes.Any(v=>!double.IsFinite(v)))
            throw new ArgumentException("Unqualified rectangular vertical column.");
        var a=c.Axes;
        // Row vectors are local axes relative to Global. Require axis-aligned signed permutation, proper rotation.
        if(a.Any(v=>Math.Abs(v)>1e-8&&Math.Abs(Math.Abs(v)-1)>1e-8)||
           Enumerable.Range(0,3).Any(i=>Math.Abs(Enumerable.Range(0,3).Sum(j=>a[3*i+j]*a[3*i+j])-1)>1e-8)||
           Enumerable.Range(0,3).Any(i=>Math.Abs(Enumerable.Range(0,3).Sum(j=>a[3*j+i]*a[3*j+i])-1)>1e-8)||
           Math.Abs(Math.Abs(a[2])-1)>1e-8||Math.Abs(a[0])+Math.Abs(a[1])>1e-8||
           Math.Abs(a[0]*(a[4]*a[8]-a[5]*a[7])-a[1]*(a[3]*a[8]-a[5]*a[6])+a[2]*(a[3]*a[7]-a[4]*a[6])-1)>1e-8)
            throw new ArgumentException("Rotated/ambiguous column axes unsupported; review manual footprint.");
        // CSI Analysis Reference: t3 depth along local 2, t2 width along local 3.
        return Math.Abs(a[3])>0.99?(c.T3M,c.T2M):(c.T2M,c.T3M);
    }

    public static Result Create(MultiRaftHandoff.Request original,ColumnSource? observed,Options options,MultiRaftHandoff.MeshStations? stations=null)
    {
        if(!Enum.IsDefined(options.Method)||!Enum.IsDefined(options.Zone)||string.IsNullOrWhiteSpace(options.ReviewedTransferEvidence)||
            options.Footprints is null||options.Footprints.Count!=original.Source.Joints.Count||options.Footprints.Any(f=>f is null)||
            options.Footprints.Select(f=>f.Joint).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=options.Footprints.Count)
            throw new ArgumentException("Select one reviewed footprint and load transfer method for every support.");
        var fps=new List<Footprint>();var mapped=new List<MultiRaftHandoff.SupportFootprint>();
        foreach(var j in original.Source.Joints)
        {
            var f=options.Footprints.SingleOrDefault(x=>x.Joint==j.JointId)??throw new ArgumentException("Missing exact joint selection.");
            if(string.IsNullOrWhiteSpace(f.ReviewedGeometryEvidence))throw new ArgumentException("Explicit reviewed footprint evidence required.");
            double lx,ly;string frame="",section="";
            if(f.DimensionBasis=="AutomaticETABS")
            {
                if(observed is null||observed.SourceModelSha256!=original.Source.Catalog.ModelSha256||observed.Columns is null)
                    throw new ArgumentException("Automatic dimensions need exact matching ETABS source hash.");
                var c=observed.Columns.SingleOrDefault(x=>x.Joint==j.JointId)??throw new ArgumentException("Missing exact observed joint.");
                if(!Near(c.CenterX,j.GlobalXM)||!Near(c.CenterY,j.GlobalYM)||!Near(c.CenterZ,j.GlobalZM))
                    throw new ArgumentException("Column record origin disagrees with selected support.");
                (lx,ly)=Dimensions(c);frame=c.Frame;section=c.Section;
            }
            else if(f.DimensionBasis=="ManualReviewed"){lx=f.ManualX;ly=f.ManualY;}
            else throw new ArgumentException("Explicit automatic/manual dimension basis required.");
            if(!Finite(lx,ly)||lx<=0||ly<=0)throw new ArgumentException("Invalid footprint dimensions.");
            var previous=original.Footprints.Single(x=>x.JointId==j.JointId);
            mapped.Add(previous with{LengthX=lx,WidthY=ly});
            fps.Add(new(j.JointId,f.DimensionBasis,frame,section,previous.ReferenceX??j.GlobalXM,previous.ReferenceY??j.GlobalYM,lx,ly,f.ReviewedGeometryEvidence));
        }
        var request=original with{Footprints=mapped};
        // Existing finite-patch mechanics validates model provenance, signed concurrent reactions, exact roster,
        // footprint positions, mesh, loads, common geometry, zero lateral/torsion and equilibrium.
        var p=MultiRaftHandoff.Create(request,stations);
        var zones=options.Zone==StiffZone.None?Array.Empty<MultiRaftHandoff.Panel>():p.Panels.Where(x=>x.SupportJoint is not null).ToArray();
        var cases=new List<LoadCase>();
        foreach(var c in p.Cases)
        {
            IReadOnlyList<PointLoad> points=Array.Empty<PointLoad>();
            IReadOnlyList<MultiRaftHandoff.PanelPressure> pressures=c.Pressures;
            if(options.Method==LoadMethod.PointForceAndMoment)
            {
                // Point-only transfer plus explicit independent uniform pressure; never also retain finite patch traction.
                points=c.SupportTransfers.Select(t=>{
                    var n=p.Nodes.Single(n=>Near(n.X,t.ReferenceX??t.SourceX)&&Near(n.Y,t.ReferenceY??t.SourceY));
                    return new PointLoad(t.JointId,n.Id,n.X,n.Y,t.FzKn,t.MxKnM,t.MyKnM,t.FootprintLengthX,t.FootprintWidthY);
                }).ToArray();
                double q=request.AdditionalPressures.Single(x=>x.Combination==c.SourceName&&x.LimitState==c.LimitState).AdditionalDownwardKpa;
                pressures=p.Panels.Select(a=>new MultiRaftHandoff.PanelPressure(a.Id,q)).ToArray();
                double force=-points.Sum(t=>t.FzKn)+q*request.Geometry.LengthX*request.Geometry.WidthY;
                double mx=points.Sum(t=>t.MxKnM+(t.Y-request.Geometry.CenterY)*t.FzKn);
                double my=points.Sum(t=>t.MyKnM-(t.X-request.Geometry.CenterX)*t.FzKn);
                if(!Near(force,c.VerticalDownKn)||!Near(mx,c.MxKnM)||!Near(my,c.MyKnM))throw new ArgumentException("Point/patch equilibrium disagreement.");
            }
            cases.Add(new(c.SourceName,c.LimitState,c.SafeCase,c.Factor,points,pressures,c.VerticalDownKn,c.MxKnM,c.MyKnM));
        }
        bool eligible=options.Method==LoadMethod.SignedFinitePatch&&options.Zone==StiffZone.None;
        return new(request,options,fps,zones,cases,eligible,eligible?"FINITE_PATCH_MODEL_DEFINITION_SCOPE_ONLY":"PREVIEW_ONLY_NATIVE_POINT_OR_STIFF_ZONE_NOT_CHECKED");
    }
    static bool Finite(params double[] x)=>x.All(double.IsFinite);
    static bool Near(double a,double b)=>Finite(a,b)&&Math.Abs(a-b)<=1e-7*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
}
