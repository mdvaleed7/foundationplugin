using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using FoundationDesigner.ETABS;
namespace FoundationDesigner.MultiRaft.Safe22;
internal static class Program
{
    internal const string VendorDir=@"C:\Program Files\Computers and Structures\SAFE 22";
    private static JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true,RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if(args is ["--verify-actual-local-wrench",var wrenchArchive]){var wrenchBytes=File.ReadAllBytes(wrenchArchive);var wrench=ReadStrict<ActualLocalWrenchGate.Evidence>(wrenchArchive);Console.WriteLine(JsonSerializer.Serialize(ActualLocalWrenchGate.EvaluateExact(Convert.ToHexString(SHA256.HashData(wrenchBytes)),wrench),Json));return 0;}
            if(args is ["--verify-actual-local-native",var localManifest,var nativeLocal]){var localDefinition=PhysicalNativeDefinition.Prepare(ReadStrict<PhysicalNativeDefinition.Manifest>(localManifest));Console.WriteLine(JsonSerializer.Serialize(ActualLocalNativeDemand.Recover(localDefinition,ReadStrict<ActualLocalNativeDemand.Evidence>(nativeLocal)),Json));return 0;}
            if(args is ["--verify-full-width-demand",var fullWidthSpec,var fullWidthArchive]){Console.WriteLine(JsonSerializer.Serialize(SafeRaftDemandDiagnostics.ReadFullWidth(fullWidthArchive,ReadStrict<SafeRaftDemandDiagnostics.FullWidthReview>(fullWidthSpec)),Json));return 0;}
            if(args is ["--verify-c2-punch-diagnostic",var c2spec,var autoRaw,var autoUnits,var explicitRaw,var explicitUnits,var independentEvidence]){Console.WriteLine(JsonSerializer.Serialize(SafeRaftDemandDiagnostics.ReadC2(autoRaw,autoUnits,explicitRaw,explicitUnits,independentEvidence,ReadStrict<SafeRaftDemandDiagnostics.C2Review>(c2spec)),Json));return 0;}
            if(args is ["--verify-raft-native-demand",var reviewDemand,var nativeDemand,var unitsDemand]){Console.WriteLine(JsonSerializer.Serialize(SafeRaftDemandArchive.ReadReviewed(nativeDemand,unitsDemand,ReadStrict<SafeRaftDemandArchive.Review>(reviewDemand)),Json));return 0;}
            if(args is ["--audit-raft-band-roster",var bandRequest,var setback]){if(!double.TryParse(setback,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double lengthM))throw new ArgumentException("Reviewed end setback in metres required.");var input=ReadStrict<NativeRaftBandTables.Request>(bandRequest);var planned=VariableRaftRebarPlan.Automatic(input.Plan);Console.WriteLine(JsonSerializer.Serialize(new{audit=FullRaftBandQualification.Evaluate(planned.ReviewedGeometryRequest,lengthM),unresolved=planned.UnresolvedBands},Json));return 0;}
            if(args is ["--verify-region-rebar",var regionReview,var regionEvidence]){Console.WriteLine(JsonSerializer.Serialize(NativeRegionRebarReview.Verify(ReadStrict<NativeRegionRebarReview.Request>(regionReview),ReadStrict<NativeRegionRebarReview.Evidence>(regionEvidence)),Json));return 0;}
            if(args is ["--prepare-strip-grade-text",var gradeSpec,var gradeSource,var gradeOutput]){Console.WriteLine(JsonSerializer.Serialize(SafeStripGradeText.CreateNew(gradeSource,gradeOutput,ReadStrict<SafeStripGradeText.Request>(gradeSpec)),Json));return 0;}
            if(args is ["--plan-physical-critical-sections",var criticalPath]){Console.WriteLine(JsonSerializer.Serialize(PhysicalCriticalSections.Create(ReadStrict<PhysicalCriticalSections.Request>(criticalPath)),Json));return 0;}
            if(args is ["--plan-native-rebar-tables",var tablePlan]){Console.WriteLine(JsonSerializer.Serialize(NativeRaftBandTables.Prepare(ReadStrict<NativeRaftBandTables.Request>(tablePlan)),Json));return 0;}
            if(args is ["--plan-auto-variable-rebar",var autoPath]){Console.WriteLine(JsonSerializer.Serialize(VariableRaftRebarPlan.Automatic(ReadStrict<VariableRaftRebarPlan.AutomaticRequest>(autoPath)),Json));return 0;}
            if(args is ["--plan-variable-rebar",var localPath]){Console.WriteLine(JsonSerializer.Serialize(VariableRaftRebarPlan.Prepare(ReadStrict<VariableRaftRebarPlan.Request>(localPath)),Json));return 0;}
            if(args is ["--qualification-scope"]){Console.WriteLine(JsonSerializer.Serialize(FoundationQualificationScope.Report(),Json));return 0;}
            if(args is ["--verify-provided-rebar",var reviewPath,var evidencePath]){
                var request=ReadStrict<NativeProvidedRebarReview.Request>(reviewPath);var evidence=ReadStrict<NativeProvidedRebarReview.Evidence>(evidencePath);Console.WriteLine(JsonSerializer.Serialize(NativeProvidedRebarReview.Verify(request,evidence),Json));return 0;
            }
            if(args is ["--read-provided-rebar",var nativeReview,var pidText,var ticksText,"CONFIRM-READ-ONLY-PROVIDED-REBAR"]){
                var request=ReadStrict<NativeProvidedRebarReview.Request>(nativeReview);if(!int.TryParse(pidText,out int nativePid)||!long.TryParse(ticksText,out long nativeTicks)||nativePid<1||nativeTicks<1)throw new ArgumentException("Explicit PID/start ticks required.");string dllPath=Path.Combine(VendorDir,"SAFEv1.dll");if(!File.Exists(dllPath))throw new InvalidOperationException("Installed SAFE22 API required.");AssemblyLoadContext.Default.Resolving+=(c,n)=>n.Name=="SAFEv1"?c.LoadFromAssemblyPath(dllPath):null;Console.WriteLine(JsonSerializer.Serialize(ReadRebar(request,nativePid,nativeTicks),Json));return 0;
            }
            bool preparedBlankQa=args.Length==5&&args[0]=="--generate-local-yfine-prepared-blank"&&args[4]=="CONFIRM-EXACT-PREPARED-YFINE-QA-BLANK";
            bool momentXQa=args.Length==5&&args[0]=="--generate-exact-moment-x-qa"&&args[4]=="CONFIRM-EXACT-X-TRANSVERSE-QA-NO-DESIGN";
            bool physical=momentXQa||preparedBlankQa||args.Length>0&&(args[0]=="--plan-physical"||args[0]=="--generate-new-physical");
            bool alternative=args.Length>0&&(args[0]=="--plan-alternative"||args[0]=="--generate-new-alternative");
            bool planOnly=args.Length==2&&(args[0]=="--plan"||args[0]=="--plan-alternative"||args[0]=="--plan-physical");
            bool generate=momentXQa||preparedBlankQa||args.Length==5&&((args[0]=="--generate-new"&&args[4]=="CONFIRM-NEW-BLANK-MODEL-ONLY")||(args[0]=="--generate-new-alternative"&&args[4]=="CONFIRM-NEW-BLANK-ALTERNATIVE-MODEL-ONLY")||(args[0]=="--generate-new-physical"&&args[4]=="CONFIRM-NEW-BLANK-PHYSICAL-MODEL-ONLY"));
            if(!planOnly&&!generate)throw new ArgumentException("--plan input.json OR --generate-new input.json ownedPID utcStartTicks CONFIRM-NEW-BLANK-MODEL-ONLY. Alternative: --plan-alternative manifest.json OR --generate-new-alternative manifest.json ownedPID utcStartTicks CONFIRM-NEW-BLANK-ALTERNATIVE-MODEL-ONLY. Physical: --plan-physical manifest.json OR --generate-new-physical manifest.json ownedPID utcStartTicks CONFIRM-NEW-BLANK-PHYSICAL-MODEL-ONLY. No analysis command exists.");
            var bytes=File.ReadAllBytes(args[1]);if(bytes.Length>8_000_000)throw new ArgumentException("Excessive manifest size.");
            if(preparedBlankQa)PreparedBlankQaGuard.RequireManifest(Convert.ToHexString(SHA256.HashData(bytes)));
            using var document=JsonDocument.Parse(bytes);
            Unique(document.RootElement);
            SafeAlternativeDefinition.Definition? definition=null;
            PhysicalNativeDefinition.Definition? physicalDefinition=null;
            MultiRaftHandoff.Plan plan;
            if(physical){physicalDefinition=PhysicalNativeDefinition.Prepare(document.RootElement.Deserialize<PhysicalNativeDefinition.Manifest>(Json)??throw new ArgumentException("Missing physical manifest."));plan=physicalDefinition.Mesh;}
            else if(alternative)
            {
                var manifest=document.RootElement.Deserialize<SafeAlternativeDefinition.Manifest>(Json)??throw new ArgumentException("Missing alternative request.");
                definition=SafeAlternativeDefinition.Prepare(manifest);plan=definition.Mesh;
            }
            else
            {
                var r=document.RootElement.Deserialize<MultiRaftHandoff.Request>(Json)??throw new ArgumentException("Missing request.");
                plan=MultiRaftHandoff.Create(r);
            }
            if(planOnly)
            {
                // Do not expose equilibrium-reference patch pressures as a second load path in alternative output.
                object report=physicalDefinition is not null?new{status="PLAN_ONLY_PHYSICAL",physicalDefinition,structuralDesign="NOT_CHECKED",analysis="NOT_RUN"}:definition is null?new{status="PLAN_ONLY",plan,structuralDesign="NOT_CHECKED"}:
                    new{status="PLAN_ONLY_ALTERNATIVE",mesh=new{plan.Nodes,plan.Panels,plan.DesignStrips,plan.GaugeA,plan.GaugeB},alternative=definition.Loads,shearMeshStations=definition.ShearMeshStations,structuralDesign="NOT_CHECKED",analysis="NOT_RUN"};
                Console.WriteLine(JsonSerializer.Serialize(report,Json));return 0;
            }
            if(momentXQa)MomentXQaGuard.Require(Convert.ToHexString(SHA256.HashData(bytes)),physicalDefinition?.LocalOneWayWitness);
            else if(physicalDefinition?.LocalOneWayWitness?.Level is "Moment75" or "Moment37p5")throw new ArgumentException("Moment refinement diagnostic plans only; native segmented wrench extraction not qualified.");
            if(!int.TryParse(args[2],out var pid)||!long.TryParse(args[3],out var ticks)||pid<1||ticks<1)throw new ArgumentException("Explicit owned PID and start ticks required.");
            string dll=Path.Combine(VendorDir,"SAFEv1.dll");
            if(!File.Exists(dll))throw new InvalidOperationException("Installed SAFE22 API required.");
            AssemblyLoadContext.Default.Resolving+=(c,n)=>n.Name=="SAFEv1"?c.LoadFromAssemblyPath(dll):null;
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OptiStruct-MULTIRAFT-MODEL-QA");
            Directory.CreateDirectory(root);if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked output root.");
            string run=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(run);
            string fdb=Path.Combine(run,"OS_MULTIRAFT_MODEL_QA_NOT_FOR_CONSTRUCTION.FDB");
            var result=Generate(plan,physicalDefinition?.Loads??definition?.Loads,pid,ticks,fdb,physicalDefinition,preparedBlankQa);
            string json=JsonSerializer.Serialize(new{status="MODEL_DEFINITION_ONLY",sourceManifestSha256=Convert.ToHexString(SHA256.HashData(bytes)),shearMeshStations=definition?.ShearMeshStations,model=result,structuralDesign="NOT_CHECKED",analysis="NOT_RUN"},Json);
            File.WriteAllText(Path.Combine(run,"QA-report.json"),json);Console.WriteLine(json);return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static T ReadStrict<T>(string path){var bytes=File.ReadAllBytes(path);if(bytes.Length==0||bytes.Length>8_000_000)throw new ArgumentException("Input size bound.");using var document=JsonDocument.Parse(bytes);Unique(document.RootElement);return document.RootElement.Deserialize<T>(Json)??throw new ArgumentException("Invalid request.");}
    [MethodImpl(MethodImplOptions.NoInlining)] static object ReadRebar(NativeProvidedRebarReview.Request q,int pid,long ticks)=>ProvidedRebarReader.Read(q,pid,ticks);
    static void Unique(JsonElement e)
    {
        if(e.ValueKind==JsonValueKind.Object)
        {
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var property in e.EnumerateObject())
            {
                if(!seen.Add(property.Name))throw new ArgumentException("Duplicate request JSON field: "+property.Name);
                Unique(property.Value);
            }
        }
        else if(e.ValueKind==JsonValueKind.Array)
            foreach(var item in e.EnumerateArray())Unique(item);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static object Generate(MultiRaftHandoff.Plan p,ColumnLoadPreview.Result? alternative,int pid,long ticks,string fdb,PhysicalNativeDefinition.Definition? physical,bool preparedBlankQa)=>Adapter.CreateNew(p,pid,ticks,fdb,alternative,physical,preparedBlankQa);
}
