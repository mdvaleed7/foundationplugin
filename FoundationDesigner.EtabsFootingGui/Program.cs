using System.IO;
using System.Runtime.Loader;
using System.Windows;
using FoundationDesigner.ETABS;
using FoundationDesigner.ETABS24;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.EtabsFootingGui;

public static class Program
{
    private sealed record MultiSourceSelection(IReadOnlyList<EtabsCombinationAssignment> Assignments,IReadOnlyList<string> JointIds);
    [STAThread]
    public static int Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving+=(context,name)=>
        {
            if(name.Name!="ETABSv1") return null;
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Computers and Structures","ETABS 24","ETABSv1.dll");
            return File.Exists(path)?context.LoadFromAssemblyPath(path):null;
        };
        if(args.Length is 4 or 7 && args[0]=="--read-only-probe")
        {
            if(!int.TryParse(args[1],out int pid)||pid<1) return 2;
            try
            {
                var native=Etabs24CombinationSession.AttachExisting(pid,args[2]);
                var catalog=native.ReadCatalog();
                object data=catalog;
                if(args.Length==7)
                    data=native.ImportFootingSource(catalog,new[]{
                        new EtabsCombinationAssignment(args[5],LoadCombinationType.Service),
                        new EtabsCombinationAssignment(args[6],LoadCombinationType.Ultimate)},args[4]);
                File.WriteAllText(args[3],System.Text.Json.JsonSerializer.Serialize(data,
                    new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
                return 0;
            }
            catch(Exception ex) { File.WriteAllText(args[3],ex.ToString()); return 1; }
        }
        if(args is ["--read-column-footprints",var columnPid,var columnPath,var columnSelection,var columnOutput])
        {
            try
            {
                if(!int.TryParse(columnPid,out int pid)||pid<1||File.Exists(columnOutput))throw new ArgumentException("Explicit PID and new output required.");
                var opt=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web){UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
                var joints=System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText(columnSelection),opt)??throw new ArgumentException("Missing exact joint selection.");
                var native=Etabs24CombinationSession.AttachExisting(pid,columnPath);
                var result=native.ReadColumnFootprints(native.ReadCatalog(),joints);
                using var stream=new FileStream(columnOutput,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                System.Text.Json.JsonSerializer.Serialize(stream,result,opt);return 0;
            }
            catch(Exception e){System.Diagnostics.Trace.WriteLine(e);return 1;}
        }
        if(args is ["--read-multi-source",var pidText,var modelPath,var selectionPath,var outputPath])
        {
            try
            {
                if(!int.TryParse(pidText,out int pid)||pid<1||File.Exists(outputPath))throw new ArgumentException("Require explicit PID and new output file.");
                var options=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
                    {RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true};
                var selection=System.Text.Json.JsonSerializer.Deserialize<MultiSourceSelection>(File.ReadAllText(selectionPath),options)
                    ??throw new ArgumentException("Missing multi-support selection.");
                var native=Etabs24CombinationSession.AttachExisting(pid,modelPath);
                var catalog=native.ReadCatalog();
                var source=native.ImportMultiRaftSource(catalog,selection.Assignments,selection.JointIds);
                using var stream=new FileStream(outputPath,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                System.Text.Json.JsonSerializer.Serialize(stream,source,options);
                return 0;
            }
            catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex);return 1;}
        }
        if(args is ["--offline-mesh-aligned-cuts",var alignedManifest,var alignedRaw,var alignedRawSha,var alignedAnalysis,var alignedAnalysisSha,var alignedModelSha,var alignedReport])
        {
            try
            {
                var opts=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
                {RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,WriteIndented=true};
                var m=System.Text.Json.JsonSerializer.Deserialize<SafeAlternativeDefinition.Manifest>(File.ReadAllText(alignedManifest),opts)??throw new ArgumentException("Missing manifest.");
                var evidence=NativeAlignedEvidence.Evaluate(m,alignedRaw,alignedRawSha,alignedAnalysis,alignedAnalysisSha,alignedModelSha);
                using var f=new FileStream(alignedReport,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                System.Text.Json.JsonSerializer.Serialize(f,evidence,opts);return 0;
            }
            catch(Exception e){File.WriteAllText(alignedReport+".error.txt",e.ToString());return 1;}
        }
        if(args is [var cutMode,var manifest,var layoutFile,var rawFile,var rawSha,var analysisFile,var analysisSha,var modelSha,var newReport] && cutMode is "--offline-native-cuts" or "--offline-alternative-native-cuts")
        {
            try
            {
                var opts=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
                {RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,WriteIndented=true};
                ColumnLoadPreview.Result? alternative=null;MultiRaftHandoff.Plan? refinedPlan=null;MultiRaftHandoff.Request request;
                if(cutMode=="--offline-alternative-native-cuts")
                {
                    var alt=System.Text.Json.JsonSerializer.Deserialize<SafeAlternativeDefinition.Manifest>(File.ReadAllText(manifest),opts)??throw new ArgumentException("Missing alternative manifest.");
                    var definition=SafeAlternativeDefinition.Prepare(alt);alternative=definition.Loads;refinedPlan=definition.Mesh;request=alternative.Request;
                }
                else request=System.Text.Json.JsonSerializer.Deserialize<MultiRaftHandoff.Request>(File.ReadAllText(manifest),opts)??throw new ArgumentException("Missing manifest.");
                var layout=System.Text.Json.JsonSerializer.Deserialize<MultiRaftShear.Layout>(File.ReadAllText(layoutFile),opts)??throw new ArgumentException("Missing layout.");
                var evidence=NativeCutEvidence.Evaluate(request,layout,rawFile,rawSha,analysisFile,analysisSha,modelSha,alternative,refinedPlan);
                using var cutOutput=new FileStream(newReport,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                System.Text.Json.JsonSerializer.Serialize(cutOutput,evidence,opts);return 0;
            }
            catch(Exception e){System.Diagnostics.Trace.WriteLine(e);return 1;}
        }
        if(args is ["--offline-design-review",var jsonInput,var newOutput])
        {
            try
            {
                var review=ReviewedDesignFiles.Read(jsonInput);
                var result=FoundationDesigner.Core.Analysis.ReviewedRaftDesign.Run(review.Request);
                using var stream=new FileStream(newOutput,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                System.Text.Json.JsonSerializer.Serialize(stream,new ReviewedDesignFiles.Output(review.InputSha256,
                    "Offline reviewed demand only, not a native SAFE code result.",review.Request,result),ReviewedDesignFiles.Json);
                return 0;
            }
            catch(ArgumentException){return 2;}
            catch(System.Text.Json.JsonException){return 2;}
            catch(IOException){return 3;}
            catch(UnauthorizedAccessException){return 3;}
        }
        var app=new Application();
        if(args is ["--render-multi-strip-smoke",var multiDemo,var multiOutput])
        {
            try { new WorkflowWindow((_,_)=>throw new InvalidOperationException("Host use disabled in strip smoke.")).SmokeMultiRaft(multiDemo,multiOutput);return 0; }
            catch(Exception e){Directory.CreateDirectory(multiOutput);File.WriteAllText(Path.Combine(multiOutput,"smoke-error.txt"),e.ToString());return 1;}
        }
        if(args is ["--render-design-smoke",var demo,var output])
        {
            try
            {
                new WorkflowWindow((_,_)=>throw new InvalidOperationException("Host use disabled in review smoke.")).SmokeReviewedDesign(demo,output);
                return 0;
            }
            catch(Exception e)
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output,"design-smoke-error.txt"),e.ToString());
                return 1;
            }
        }
        if(args.Length==2&&args[0]=="--render-smoke")
        {
            try
            {
                new WorkflowWindow((_,_)=>new SyntheticTestConnection()).Smoke(args[1]);
                return 0;
            }
            catch(Exception ex)
            {
                Directory.CreateDirectory(args[1]);
                File.WriteAllText(Path.Combine(args[1],"smoke-error.txt"),ex.ToString());
                return 1;
            }
        }
        return app.Run(new WorkflowWindow((pid,path)=>new LiveConnection(Etabs24CombinationSession.AttachExisting(pid,path))));
    }
}
internal sealed class SyntheticTestConnection:IConnection
{
    public EtabsCombinationCatalog ReadCatalog()=>new(new("SYNTHETIC-UI-ONLY.edb","24.0.0","kN_m_C",true),new string('a',64),
        new EtabsDefinedCombination[]{
            new("Misleading-ULS-label",0,true,CombinationAvailability.Ready,new[]{new EtabsLoadTerm("FakeDead","LoadCase",1)}),
            new("Misleading-service-label",0,true,CombinationAvailability.Ready,new[]{new EtabsLoadTerm("FakeDead","LoadCase",1.5)}),
            new("Mock Envelope",1,true,CombinationAvailability.UnsupportedType,new[]{new EtabsLoadTerm("FakeDead","LoadCase",1)})});
    public BoundFootingSource Read(EtabsCombinationCatalog catalog,IReadOnlyList<EtabsCombinationAssignment> choices,string joint)
    {
        var requests=EtabsExplicitAssignments.Build(catalog,choices);
        var result=requests.Select(r=>
        {
            bool sls=r.Classification==LoadCombinationType.Service;
            double p=sls?400:600,mx=sls?30:45,my=sls?-20:-30;
            return new ImportedEtabsReaction(new(joint,"mock-1",r.Name,"Single Value",0,0,0,p,-mx,-my,0,true,true),
                r,joint,0,0,p,mx,my,0);
        }).ToArray();
        return new(catalog,new(joint,10,20,.5),new(catalog.Model,DateTimeOffset.Parse("2026-12-22T00:00:00Z"),result));
    }
}
