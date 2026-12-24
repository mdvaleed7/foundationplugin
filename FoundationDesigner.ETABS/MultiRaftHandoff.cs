using FoundationDesigner.Core.Models;
using System.Diagnostics.CodeAnalysis;

namespace FoundationDesigner.ETABS;

/// <summary>Rectangular vertical-load raft model-definition stage. Explicitly NOT a local code design.</summary>
public static class MultiRaftHandoff
{
    public sealed record SupportFootprint(string JointId,double LengthX,double WidthY,bool MonolithicSignedTransferReviewed,double? ReferenceX=null,double? ReferenceY=null,string? ReviewedReferenceEvidence=null);
    public sealed record Source(EtabsCombinationCatalog Catalog,IReadOnlyList<EtabsJointLocation> Joints,EtabsReactionImport Import);
    public sealed record Geometry(double CenterX,double CenterY,double ShellZ,double LengthX,double WidthY,double Thickness,double TargetPanel,double NominalBandWidthM=1);
    public sealed record Soil(double StiffnessKnPerM3,double GrossAllowableKpa,bool RequireNoUpliftAtSls);
    public sealed record Uniform(string Combination,string LimitState,double AdditionalDownwardKpa);
    public sealed record Request(Source Source,IReadOnlyList<SupportFootprint> Footprints,Geometry Geometry,Soil Soil,
        SafeFoundationHandoff.Material Material,bool NumericalInPlaneGaugesAttested,string SelfWeightTreatment,
        IReadOnlyList<Uniform> AdditionalPressures,RaftDesignInputs.Grades Grades);
    public sealed record Node(string Id,double X,double Y,double Z);
    public sealed record Panel(string Id,string[] NodeIds,double X,double Y,double AreaM2,string? SupportJoint);
    public sealed record DesignStrip(string Name,string Layer,string StartNode,string EndNode,
        double StartX,double StartY,double EndX,double EndY,double LeftWidthM,double RightWidthM,double BandLowerM,double BandUpperM);
    public sealed record PanelPressure(string PanelId,double DownwardKpa);
    public sealed record Transfer(string JointId,double FzKn,double MxKnM,double MyKnM,double SourceX,double SourceY,double SourceZ,
        double FootprintLengthX,double FootprintWidthY,double ActualForceKn,double ActualMxKnM,double ActualMyKnM,double? ReferenceX=null,double? ReferenceY=null,double? OriginalMxKnM=null,double? OriginalMyKnM=null);
    public sealed record Case(string SourceName,string LimitState,string SafeCase,string SafePattern,double Factor,bool AlreadyCombined,
        IReadOnlyList<Transfer> SupportTransfers,IReadOnlyList<PanelPressure> Pressures,double VerticalDownKn,double MxKnM,double MyKnM,
        double RigidQMinKpa,double RigidQMaxKpa,string SlsScreen);
    public sealed record Plan(Request Request,IReadOnlyList<Node> Nodes,IReadOnlyList<Panel> Panels,string GaugeA,string GaugeB,
        IReadOnlyList<Case> Cases,IReadOnlyList<DesignStrip> DesignStrips,string StructuralDesignStatus);

    public sealed record MeshStations(IReadOnlyList<double> X,IReadOnlyList<double> Y,bool UseExactTensorGrid=false);
    public static Plan Create(Request r,MeshStations? stations=null)
    {
        ArgumentNullException.ThrowIfNull(r);
        Need(r.Source is not null&&r.Footprints is not null&&r.Geometry is not null&&r.Soil is not null&&r.Material is not null&&r.AdditionalPressures is not null,
            "Require explicit source, load footprints and selected engineering inputs.");
        var source=r.Source;var g=r.Geometry;var soil=r.Soil;var mat=r.Material;
        Need(Finite(g.CenterX,g.CenterY,g.ShellZ)&&Positive(g.LengthX,g.WidthY,g.Thickness,g.TargetPanel,g.NominalBandWidthM,soil.StiffnessKnPerM3,soil.GrossAllowableKpa)
            &&Positive(mat.ElasticModulusKpa,mat.CompressiveStrengthMpa)&&Finite(mat.PoissonRatio,mat.ThermalCoefficientPerC)
            &&mat.PoissonRatio>=0&&mat.PoissonRatio<.5&&!string.IsNullOrWhiteSpace(mat.Name),
            "Explicit finite positive raft, soil, material values required.");
        RaftDesignInputs.Verify(r.Grades,mat);
        Need(r.NumericalInPlaneGaugesAttested&&r.SelfWeightTreatment is "IncludedInSuppliedActions" or "ExcludedExplicitly",
            "Review nonphysical in-plane gauges and explicit no-implicit-selfweight treatment.");
        Need(source.Catalog is not null&&source.Catalog.Model is not null&&source.Import is not null&&source.Import.Model is not null&&
            source.Import.Reactions is not null&&source.Import.Reactions.All(a=>a is not null&&a.SourceDefinition is not null&&a.SourceRow is not null)&&
            source.Joints is not null&&r.AdditionalPressures.All(a=>a is not null), "Malformed source arrays or case data.");
        Need(source.Catalog.Model==source.Import.Model&&source.Catalog.Model.Locked&&
            Version.TryParse(source.Catalog.Model.ProductVersion,out var version)&&version.Major==24&&
            source.Catalog.ModelSha256 is {Length:64}&&source.Catalog.ModelSha256.All(Uri.IsHexDigit),
            "Require exact locked ETABS24 source catalog and provenance hash.");
        var (force,length)=source.Catalog.Model.Units switch
        {
            "kN_m_C"=>(1d,1d),"kN_mm_C"=>(1d,.001d),"kN_cm_C"=>(1d,.01d),
            "N_m_C"=>(.001d,1d),"N_mm_C"=>(.001d,.001d),"N_cm_C"=>(.001d,.01d),
            _=>throw new ArgumentException("Unsupported source units.")
        };
        Need(source.Joints.Count is >=2 and <=25&&source.Joints.All(j=>j is not null&&Finite(j.GlobalXM,j.GlobalYM,j.GlobalZM)
                &&!string.IsNullOrWhiteSpace(j.JointId)&&j.GlobalZM>=g.ShellZ)&&
            source.Joints.Select(j=>j.JointId).Distinct(StringComparer.OrdinalIgnoreCase).Count()==source.Joints.Count&&
            r.Footprints.Count==source.Joints.Count&&r.Footprints.All(f=>f is not null&&Positive(f.LengthX,f.WidthY))&&
            r.Footprints.Select(f=>f.JointId).Distinct(StringComparer.OrdinalIgnoreCase).Count()==r.Footprints.Count,
            "Require 2-25 selected distinct support joints and one explicit positive footprint per joint.");
        var bounds=source.Joints.Select(j=>{
            var f=r.Footprints.SingleOrDefault(x=>x.JointId==j.JointId)??throw new ArgumentException("Missing exact joint footprint.");
            Need(f.ReferenceX.HasValue==f.ReferenceY.HasValue&&(!f.ReferenceX.HasValue||(Finite(f.ReferenceX.Value,f.ReferenceY!.Value)&&!string.IsNullOrWhiteSpace(f.ReviewedReferenceEvidence))),"Explicit finite X/Y reference and reviewed source-to-target evidence required."); double tx=f.ReferenceX??j.GlobalXM,ty=f.ReferenceY??j.GlobalYM; return (j,f,tx,ty,x0:tx-f.LengthX/2,x1:tx+f.LengthX/2,y0:ty-f.WidthY/2,y1:ty+f.WidthY/2);
        }).ToArray();
        double x0=g.CenterX-g.LengthX/2,x1=g.CenterX+g.LengthX/2,y0=g.CenterY-g.WidthY/2,y1=g.CenterY+g.WidthY/2;
        Need(bounds.All(b=>b.x0>x0&&b.x1<x1&&b.y0>y0&&b.y1<y1),"Only entirely interior rectangular footprints accepted; edge/corner excluded.");
        for(int i=0;i<bounds.Length;i++)for(int j=i+1;j<bounds.Length;j++)
            Need(bounds[i].x1<=bounds[j].x0||bounds[j].x1<=bounds[i].x0||bounds[i].y1<=bounds[j].y0||bounds[j].y1<=bounds[i].y0,
                "Overlapping load footprints unsupported.");
        var first=source.Import.Reactions.Where(a=>a.Joint==source.Joints[0].JointId).Select(a=>a.SourceDefinition).ToArray();
        var requests=EtabsExplicitAssignments.Build(source.Catalog,first.Select(a=>new EtabsCombinationAssignment(a.Name,a.Classification)).ToArray());
        Need(requests.Any(x=>x.Classification==LoadCombinationType.Service)&&requests.Any(x=>x.Classification==LoadCombinationType.Ultimate)&&
            first.SequenceEqual(requests)&&source.Import.Reactions.Count==requests.Count*source.Joints.Count&&
            r.AdditionalPressures.Count==requests.Count,"Every selected support requires the exact same complete SLS/ULS roster and explicit case pressure.");
        var bandsA=RaftDesignInputs.Bands("A",y0,y1,g.NominalBandWidthM); // A runs along +X, across Y
        var bandsB=RaftDesignInputs.Bands("B",x0,x1,g.NominalBandWidthM); // B runs along +Y, across X
        Need(stations is null||stations.X is not null&&stations.Y is not null&&stations.X.Count<=100&&stations.Y.Count<=100&&
            (stations.UseExactTensorGrid||(stations.X.All(v=>double.IsFinite(v)&&v>x0&&v<x1)&&stations.Y.All(v=>double.IsFinite(v)&&v>y0&&v<y1))),"Invalid bounded mesh stations.");
        var mandatoryX=bounds.SelectMany(b=>new[]{b.x0,b.tx,b.x1}).Append(g.CenterX).Concat(bandsB.SelectMany(b=>new[]{b.Lower,b.Center,b.Upper}));
        var mandatoryY=bounds.SelectMany(b=>new[]{b.y0,b.ty,b.y1}).Append(g.CenterY).Concat(bandsA.SelectMany(b=>new[]{b.Lower,b.Center,b.Upper}));
        var x=stations?.UseExactTensorGrid==true?ExactGrid(stations.X,x0,x1,g.TargetPanel,mandatoryX):Grid(x0,x1,g.TargetPanel,mandatoryX.Concat(stations?.X??Array.Empty<double>()));
        var y=stations?.UseExactTensorGrid==true?ExactGrid(stations.Y,y0,y1,g.TargetPanel,mandatoryY):Grid(y0,y1,g.TargetPanel,mandatoryY.Concat(stations?.Y??Array.Empty<double>()));
        Need((long)(x.Length-1)*(y.Length-1)<=4096,"Mesh exceeds 4096 panel limit.");
        var nodes=new List<Node>(); string[,] ids=new string[x.Length,y.Length];
        for(int i=0;i<x.Length;i++)for(int j=0;j<y.Length;j++){ids[i,j]=$"MR_N_{i}_{j}";nodes.Add(new(ids[i,j],x[i],y[j],g.ShellZ));}
        var panels=new List<Panel>();
        for(int i=0;i<x.Length-1;i++)for(int j=0;j<y.Length-1;j++){
            double cx=(x[i]+x[i+1])/2,cy=(y[j]+y[j+1])/2,area=(x[i+1]-x[i])*(y[j+1]-y[j]);
            string? support=bounds.Where(b=>cx>b.x0&&cx<b.x1&&cy>b.y0&&cy<b.y1).Select(b=>b.j.JointId).SingleOrDefault();
            Need(Positive(area),"Degenerate panel.");
            panels.Add(new($"MR_A_{i}_{j}",[ids[i,j],ids[i+1,j],ids[i+1,j+1],ids[i,j+1]],cx,cy,area,support));
        }
        Need(Near(panels.Sum(p=>p.AreaM2),g.LengthX*g.WidthY),"Raft mesh area not conserved.");
        foreach(var b in bounds)Need(Near(panels.Where(p=>p.SupportJoint==b.j.JointId).Sum(p=>p.AreaM2),b.f.LengthX*b.f.WidthY),
            "Explicit support footprint is not fully represented by mesh panels.");
        int centerX=Array.IndexOf(x,g.CenterX),centerY=Array.IndexOf(y,g.CenterY);
        Need(centerX>=0&&centerY>=0,"Numerical gauge location absent.");
        var strips=new List<DesignStrip>();
        foreach(var b in bandsA)
        {
            int j=Array.IndexOf(y,b.Center);Need(j>=0,"A strip center is not a mesh node.");
            strips.Add(new(b.Name,"A",ids[0,j],ids[x.Length-1,j],x0,b.Center,x1,b.Center,b.HalfWidth,b.HalfWidth,b.Lower,b.Upper));
        }
        foreach(var b in bandsB)
        {
            int i=Array.IndexOf(x,b.Center);Need(i>=0,"B strip center is not a mesh node.");
            strips.Add(new(b.Name,"B",ids[i,0],ids[i,y.Length-1],b.Center,y0,b.Center,y1,b.HalfWidth,b.HalfWidth,b.Lower,b.Upper));
        }
        var cases=new List<Case>();
        for(int k=0;k<requests.Count;k++){
            var req=requests[k];string state=req.Classification==LoadCombinationType.Service?"SLS":"ULS";
            var extra=r.AdditionalPressures.SingleOrDefault(a=>a.Combination==req.Name&&a.LimitState==state)??throw new ArgumentException("Missing exact uniform case pressure.");
            Need(Finite(extra.AdditionalDownwardKpa)&&extra.AdditionalDownwardKpa>=0,"Uniform downward pressure must be supplied explicitly.");
            var pressures=panels.ToDictionary(p=>p.Id,_=>extra.AdditionalDownwardKpa,StringComparer.Ordinal);
            var transfers=new List<Transfer>();
            double down=extra.AdditionalDownwardKpa*g.LengthX*g.WidthY,mx=0,my=0;
            foreach(var b in bounds){
                var reaction=source.Import.Reactions.SingleOrDefault(a=>a.Joint==b.j.JointId&&a.SourceDefinition.Name==req.Name)
                    ??throw new ArgumentException("Missing or duplicate support case row.");
                var row=reaction.SourceRow;
                double[] norm=[-row.F1*force,-row.F2*force,row.F3*force,-row.M1*force*length,-row.M2*force*length,-row.M3*force*length];
                Need(reaction.SourceDefinition==req&&row.Joint==b.j.JointId&&row.Source==req.Name&&
                    row.LocalAxesAreGlobal&&row.VerticalDisplacementRestrained&&!string.IsNullOrWhiteSpace(row.Element)&&
                    (row.StepType=="Single Value"||string.IsNullOrWhiteSpace(row.StepType))&&row.Step==0&&norm.All(double.IsFinite)&&
                    norm.SequenceEqual(new[]{reaction.FxKn,reaction.FyKn,reaction.FzCompressionKn,reaction.MxKnM,reaction.MyKnM,reaction.MzKnM}),
                    "Unverified signed concurrent reaction row.");
                Need(Math.Abs(norm[0])<=1e-10&&Math.Abs(norm[1])<=1e-10&&Math.Abs(norm[5])<=1e-10,
                    $"Support {b.j.JointId} / {req.Name}: lateral or torsional actions unsupported; never silently dropped.");
                // Transfer signed source action to reviewed target reference. Mtarget=Msource+(rSource-rTarget)×F. Vertical z translation adds no vertical-load moment.
                var pset=panels.Where(p=>p.SupportJoint==b.j.JointId).ToArray();
                double pDown=norm[2];var shifted=ReviewedReferenceShift.Move(new(b.j.GlobalXM,b.j.GlobalYM,b.j.GlobalZM),new(b.tx,b.ty,g.ShellZ),new(norm[0],norm[1],-pDown),new(norm[3],norm[4],norm[5]));double targetMx=shifted.TargetMoment.X,targetMy=shifted.TargetMoment.Y;Need(Math.Abs(shifted.TargetMoment.Z)<=1e-10,"Shifted torsion not supported."); double area=pset.Sum(p=>p.AreaM2),sx=pset.Sum(p=>p.AreaM2*Math.Pow(p.X-b.tx,2)),
                    sy=pset.Sum(p=>p.AreaM2*Math.Pow(p.Y-b.ty,2));
                Need(Positive(area,sx,sy),"Need separate cells in both directions of every support footprint.");
                double actual=0,ax=0,ay=0;
                foreach(var p in pset){
                    // Piecewise-uniform signed traction. Centroid moments exactly recovered by
                    // discrete second moments, not the continuous affine denominator.
                    double q=pDown/area+targetMy*(p.X-b.tx)/sx-targetMx*(p.Y-b.ty)/sy;
                    Need(Finite(q)&&(q>=-1e-10||b.f.MonolithicSignedTransferReviewed),
                        $"Support {b.j.JointId}: upward/mixed applied traction requires explicit monolithic transfer review; not a soil-contact test.");
                    pressures[p.Id]+=q;actual+=q*p.AreaM2;ax-=q*p.AreaM2*(p.Y-b.ty);ay+=q*p.AreaM2*(p.X-b.tx);
                }
                Need(Near(actual,pDown)&&Near(ax,targetMx)&&Near(ay,targetMy),"Per-support force/moment balance did not close.");
                transfers.Add(new(b.j.JointId,-pDown,targetMx,targetMy,b.j.GlobalXM,b.j.GlobalYM,b.j.GlobalZM,b.f.LengthX,b.f.WidthY,actual,ax,ay,b.tx,b.ty,norm[3],norm[4]));
                down+=pDown;mx+=norm[3]-(b.j.GlobalYM-g.CenterY)*pDown;my+=norm[4]+(b.j.GlobalXM-g.CenterX)*pDown;
            }
            Need(Positive(down)&&Math.Abs(mx)<down*g.WidthY/2&&Math.Abs(my)<down*g.LengthX/2,
                "Positive net compression resultant must lie strictly within raft footprint.");
            double recovered=panels.Sum(p=>pressures[p.Id]*p.AreaM2),
                rx=-panels.Sum(p=>pressures[p.Id]*p.AreaM2*(p.Y-g.CenterY)),
                ry=panels.Sum(p=>pressures[p.Id]*p.AreaM2*(p.X-g.CenterX));
            Need(Near(recovered,down)&&Near(rx,mx)&&Near(ry,my),"Global panel force/moment balance failed.");
            double q0=down/(g.LengthX*g.WidthY),excursion=6*Math.Abs(mx)/(g.LengthX*g.WidthY*g.WidthY)+6*Math.Abs(my)/(g.WidthY*g.LengthX*g.LengthX);
            double min=q0-excursion,max=q0+excursion;
            string screen=state=="ULS"?"NOT_CHECKED_ULS_STRUCTURE":
                min<=0?"REQUIRES_NONLINEAR_CONTACT_SLS":max>soil.GrossAllowableKpa?"REVISE_BEARING_SLS":"WITHIN_RIGID_PRELIMINARY_SCREEN";
            if(state=="SLS"&&min<=0&&soil.RequireNoUpliftAtSls)screen="REVISE_NO_UPLIFT_SLS";
            cases.Add(new(req.Name,state,$"MR_{state}_{k+1:000}",$"MR_P_{k+1:000}",1,true,transfers.AsReadOnly(),
                panels.Select(p=>new PanelPressure(p.Id,pressures[p.Id])).ToArray(),down,mx,my,min,max,screen));
        }
        return new(r,nodes.AsReadOnly(),panels.AsReadOnly(),ids[centerX,centerY],ids[x.Length-1,centerY],cases.AsReadOnly(),strips.AsReadOnly(),"NOT_CHECKED");
    }
    private static double[] ExactGrid(IReadOnlyList<double> v,double a,double b,double target,IEnumerable<double> mandatory)
    {
        Need(v.Count is >=2 and <=100&&v[0]==a&&v[^1]==b&&v.All(double.IsFinite)&&
            v.Zip(v.Skip(1),(lo,hi)=>hi-lo).All(d=>d>1e-8&&d<=target+1e-9)&&mandatory.All(v.Contains),
            "Exact tensor grid must preserve all mandatory stations, extents and maximum span.");
        return v.ToArray();
    }

    private static double[] Grid(double a,double b,double target,IEnumerable<double> mandatory)
    {
        var breaks=mandatory.Append(a).Append(b).Distinct().Order().ToArray();
        var result=new List<double>{a};
        for(int i=1;i<breaks.Length;i++){
            double dx=breaks[i]-breaks[i-1];
            double requested=Math.Ceiling(dx/target);
            Need(Positive(dx)&&Finite(requested)&&requested<=128,"Mesh interval too fine.");
            int n=Math.Max(1,(int)requested);
            for(int j=1;j<n;j++) result.Add(breaks[i-1]+dx*j/n);
            result.Add(breaks[i]);
        }
        Need(result.Count<=129&&result.Zip(result.Skip(1),(u,v)=>v-u).All(d=>d>1e-8),"Degenerate or excessive mesh.");
        return result.ToArray();
    }
    private static bool Near(double a,double b)=>Finite(a,b)&&Math.Abs(a-b)<=1e-7*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
    private static bool Finite(params double[] n)=>n.All(double.IsFinite);
    private static bool Positive(params double[] n)=>Finite(n)&&n.All(x=>x>0);
    private static void Need([DoesNotReturnIf(false)] bool yes,string text){if(!yes)throw new ArgumentException(text);}
}
