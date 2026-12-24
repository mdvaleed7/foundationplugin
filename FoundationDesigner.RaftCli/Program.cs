using System.Text.Json;
using System.Text.Json.Serialization;
using FoundationDesigner.Core.Analysis;

const int MaxInputBytes=256*1024;
var options=new JsonSerializerOptions
{
    PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
    UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
    WriteIndented=true
};

if(args.Length==1 && args[0] is "--help" or "-h")
{
    Console.Out.WriteLine("FoundationDesigner.RaftCli <input.json> > result.json");
    Console.Out.WriteLine("Modes: full_contact, compression_only. Units: m, kN, kPa. Analysis only; design not checked.");
    Console.Out.WriteLine("--replay-symmetric-shear <coarse-folder> <plan-sha> <raw-sha> <fdb-sha> <fine-folder> <plan-sha> <raw-sha> <fdb-sha> (synthetic demand only; not design)");
    return 0;
}
if(args is ["--plan-physical-regions" or "--plan-wall-transfer",var manifest])
{
    try
    {
        using var file=File.OpenRead(manifest);if(file.Length is <=0 or >MaxInputBytes)return Failure(2,"INVALID_INPUT","Input size bound.");
        using var json=JsonDocument.Parse(file);RejectDuplicateProperties(json.RootElement);
        object result=args[0]=="--plan-physical-regions"?PhysicalRaftRegions.Create(json.RootElement.Deserialize<PhysicalRaftRegions.Request>(options)??throw new ArgumentException("Missing physical request")):
            RunWall(json.RootElement.Deserialize<WallPlanInput>(options)??throw new ArgumentException("Missing wall request"));
        return Emit(0,new{status="OFFLINE_PLAN_ONLY",structuralDesign="NOT_CHECKED",analysis="NOT_RUN",result});
    }
    catch(JsonException e){return Failure(2,"INVALID_INPUT",e.Message);}
    catch(ArgumentException e){return Failure(2,"INVALID_INPUT",e.Message);}
    catch(IOException){return Failure(2,"INVALID_INPUT","Cannot read input.");}
}
if(args is ["--replay-symmetric-shear",var coarseFolder,var coarsePlanSha,var coarseRawSha,var coarseFdbSha,var fineFolder,var finePlanSha,var fineRawSha,var fineFdbSha])
{
    try
    {
        var result=SymmetricNativeShearWitness.ReplayPair(new(coarseFolder,coarsePlanSha,coarseRawSha,coarseFdbSha),new(fineFolder,finePlanSha,fineRawSha,fineFdbSha));
        return Emit(result.Status=="TWO_MESH_SYMMETRIC_DEMAND_WITHIN"?0:3,result);
    }
    catch(Exception ex) when(ex is ArgumentException or IOException or JsonException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException or FormatException or OverflowException)
    {
        return Failure(3,"SYNTHETIC_DEMAND_NOT_CHECKED",ex.Message);
    }
}

if(args.Length!=1) return Failure(2,"INVALID_INPUT","Supply exactly one JSON input path.");
try
{
    using var file=File.OpenRead(args[0]);
    if(file.Length is <=0 or >MaxInputBytes) return Failure(2,"INVALID_INPUT","Input must be nonempty and at most 256 KiB.");
    using var json=JsonDocument.Parse(file);
    RejectDuplicateProperties(json.RootElement);
    var input=json.RootElement.Deserialize<RaftInput>(options);
    if(input is null || input.SchemaVersion!=1 || input.Mode is not ("full_contact" or "compression_only") ||
        input.Loads is null || input.Loads.Count is <1 or >64 || input.Loads.Any(p=>p is null))
        return Failure(2,"INVALID_INPUT","Expected schemaVersion 1, explicit mode, and 1–64 non-null patches.");
    var p=new FreeEdgeRaft.Input(input.LengthM,input.WidthM,input.ThicknessM,input.ElasticModulusKpa,
        input.Poisson,input.VerticalSpringKnPerM3,input.Loads.Select(l=>new FreeEdgeRaft.Patch(
            l.XMinM,l.XMaxM,l.YMinM,l.YMaxM,l.PressureKpa,l.GradientXKpaPerM,l.GradientYKpaPerM)).ToArray());
    var r=input.Mode=="full_contact" ? FreeEdgeRaft.Solve(p) : FreeEdgeRaft.SolveCompressionOnlyCandidate(p);
    var demandInput=input.Demands??[];
    if(demandInput.Count>24||demandInput.Any(a=>a is null||string.IsNullOrWhiteSpace(a.Id)||a.Id.Length>100)||
        demandInput.Select(a=>a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=demandInput.Count)
        return Failure(2,"INVALID_INPUT","Supply at most 24 distinct, explicit demand request IDs.");
    if(demandInput.Count>0 && (string.IsNullOrWhiteSpace(input.CombinationName)||input.LimitState is not ("SLS" or "ULS")))
        return Failure(2,"INVALID_INPUT","Name the precombined patch case and explicitly identify SLS or ULS before requesting demands.");
    var extractedDemands=demandInput.Select(q=>new {q.Id,q.Kind,values=Extract(q,r),designStatus="NOT_CHECKED"}).ToArray();
    return Emit(0,new
    {
        schemaVersion=1, status="BOUNDED_ANALYSIS_COMPUTED", designStatus="NOT_CHECKED",
        method=input.Mode=="full_contact"?"free-edge Kirchhoff Ritz, linear full contact":
            "free-edge Kirchhoff Ritz, experimental compression-only active set",
        input, conventions=new
        {
            xY="Plan length X and width Y from centered footprint, metres",
            loads="Signed applied pressure: positive downward; PressureKpa at each patch center",
            soil="Soil pressure positive upward, kPa; settlement positive downward, m",
            moments="Signed plate moments in kN·m/m, with sagging-consistent Mx/My; Mxy in model X/Y",
            firstMoments="Integrated first moments of vertical pressure in kN·m, not right-hand moment vector",
            qa="Order delta is p-refinement at reported sampling points, not a certified true-field error."
        },
        limitations=new[]
        {
            "13x13 reported points, not guaranteed extrema. No independent SAFE/general shell parity.",
            "No bearing, settlement acceptance, geotechnical calibration, reinforcement, punching, or code compliance check.",
            "Compression-only contact area is estimated by quadrature. This solver is bounded to its documented verification."
        },
        extractedDemands, result=r
    });
}
catch(JsonException e) { return Failure(2,"INVALID_INPUT",e.Message); }
catch(ArgumentException e) { return Failure(2,"INVALID_INPUT",e.Message); }
catch(IOException) { return Failure(2,"INVALID_INPUT","Cannot read the supplied input file."); }
catch(UnauthorizedAccessException) { return Failure(2,"INVALID_INPUT","Cannot access the supplied input file."); }
catch(InvalidOperationException e) { return Failure(3,"ANALYSIS_NOT_CHECKED",e.Message); }

object RunWall(WallPlanInput input)=>ReviewedWallTransfer.Create(input.Source,input.TargetSpacingM);

int Failure(int code,string status,string message)=>
    Emit(code,new {schemaVersion=1,status,designStatus="NOT_CHECKED",message});
int Emit(int code,object payload)
{
    Console.Out.WriteLine(JsonSerializer.Serialize(payload,options));
    return code;
}
static object Extract(DemandInput q,FreeEdgeRaft.Result r)
{
    bool rect=q.XMinM.HasValue||q.XMaxM.HasValue||q.YMinM.HasValue||q.YMaxM.HasValue;
    bool strip=q.TangentMinM.HasValue||q.TangentMaxM.HasValue;
    RaftDemands.Axis Axis()=>q.Axis switch
    {
        "X"=>RaftDemands.Axis.X,"Y"=>RaftDemands.Axis.Y,
        _=>throw new ArgumentException("Demand axis must be X or Y.")
    };
    return q.Kind switch
    {
        "strip_moment" when !rect&&q.Side is null&&q.SectionM is { } x&&q.TangentMinM is { } a&&q.TangentMaxM is { } b
            =>RaftDemands.IntegrateStripMoment(r,Axis(),x,a,b),
        "full_width_cut" when !rect&&!strip&&q.SectionM is { } x&&q.Side is ("negative" or "positive")
            =>RaftDemands.IntegrateFullWidthCut(r,Axis(),x,q.Side=="negative"?RaftDemands.FreeSide.Negative:RaftDemands.FreeSide.Positive),
        "interior_control_area" when !strip&&q.Axis is null&&q.SectionM is null&&q.Side is null&&
             q.XMinM is { } x0&&q.XMaxM is { } x1&&q.YMinM is { } y0&&q.YMaxM is { } y1
            =>RaftDemands.IntegrateInteriorControlArea(r,new(x0,x1,y0,y1)),
        _=>throw new ArgumentException($"Unexpected or missing fields for explicit demand '{q.Id}'.")
    };
}
static void RejectDuplicateProperties(JsonElement value)
{
    if(value.ValueKind==JsonValueKind.Object)
    {
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var property in value.EnumerateObject())
        {
            if(!names.Add(property.Name)) throw new JsonException($"Duplicate field: {property.Name}");
            RejectDuplicateProperties(property.Value);
        }
    }
    else if(value.ValueKind==JsonValueKind.Array)
        foreach(var item in value.EnumerateArray()) RejectDuplicateProperties(item);
}
internal sealed class RaftInput
{
    public required int SchemaVersion {get;init;}
    public required string Mode {get;init;}
    public required double LengthM {get;init;}
    public required double WidthM {get;init;}
    public required double ThicknessM {get;init;}
    public required double ElasticModulusKpa {get;init;}
    public required double Poisson {get;init;}
    public required double VerticalSpringKnPerM3 {get;init;}
    public required List<PatchInput> Loads {get;init;}
    public string? CombinationName {get;init;}
    public string? LimitState {get;init;}
    public List<DemandInput>? Demands {get;init;}
}
internal sealed class PatchInput
{
    public required double XMinM {get;init;}
    public required double XMaxM {get;init;}
    public required double YMinM {get;init;}
    public required double YMaxM {get;init;}
    public required double PressureKpa {get;init;}
    public double GradientXKpaPerM {get;init;}
    public double GradientYKpaPerM {get;init;}
}


internal sealed class DemandInput
{
    public required string Id {get;init;}
    public required string Kind {get;init;}
    public string? Axis {get;init;}
    public string? Side {get;init;}
    public double? SectionM {get;init;}
    public double? TangentMinM {get;init;}
    public double? TangentMaxM {get;init;}
    public double? XMinM {get;init;}
    public double? XMaxM {get;init;}
    public double? YMinM {get;init;}
    public double? YMaxM {get;init;}
}

public record WallPlanInput(ReviewedWallTransfer.Source Source,double TargetSpacingM);
