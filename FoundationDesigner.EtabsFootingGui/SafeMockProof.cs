using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using FoundationDesigner.ETABS;

namespace FoundationDesigner.EtabsFootingGui;

internal static class SafeMockProof
{
    internal static void Run(SafeFoundationHandoff.Manifest manifest,string dir)
    {
        string root=Path.Combine(dir,"mock-only"),request=Path.Combine(root,"manifest"),outputRoot=Path.Combine(root,"output"),outDir=Path.Combine(outputRoot,"fresh-one-run");
        Directory.CreateDirectory(request); Directory.CreateDirectory(outDir);
        string path=Path.Combine(outDir,"OS_FOOTING_QA_NOT_FOR_CONSTRUCTION.FDB");
        File.WriteAllText(path,"MOCK TEXT PLACEHOLDER - NOT A SAFE MODEL");
        var owned=new OwnedSafe22(33333,639019711234567891,OwnedSafe22.ExpectedExe);
        string[] args=SafeGuiHandoff.Arguments(Path.Combine(request,"source manifest.json"),owned,true);
        if(!args.SequenceEqual(new[]{"--generate",Path.Combine(request,"source manifest.json"),"33333","639019711234567891","--analyze"}))
            throw new InvalidOperationException("Launch argument boundaries, flags or exact ticks failed.");
        string hash=SafeGuiHandoff.Hash(SafeGuiHandoff.ManifestJson(manifest));
        var mappings=manifest.IndependentCases.Select((c,i)=>new{safeCase=$"c{i}",input=c}).ToArray();
        var analysis=manifest.IndependentCases.Select((c,i)=>new
        {
            safeCase=$"c{i}",status=4,equilibrium=true,
            baseReactionKn=new{fx=-c.ForceGlobalKn.Fx,fy=-c.ForceGlobalKn.Fy,
                fz=-c.ForceGlobalKn.Fz+c.UniformAdditionalDownwardPressureKpa*manifest.Geometry.LengthXM*manifest.Geometry.WidthYM},
            baseMomentsAtBearingCenterKnM=new{mx=-c.MomentAtBaseCenterKnM.Mx,my=-c.MomentAtBaseCenterKnM.My,mz=-c.MomentAtBaseCenterKnM.Mz},
            peakCompressionKpa=50d,minimumCompressionKpa=15d,maxEdgeUpliftM=-.001,
            centerU3M=-.002,sampledNoUplift=c.LimitState=="SLS"?(bool?)true:null,pressureRows=16,
            contactGapWitnessCount=0,contactGapWitness="No witness at sampled perimeter",
            contactEstimate=new{contactAreaM2=manifest.Geometry.LengthXM*manifest.Geometry.WidthYM,gapAreaM2=0d,
                meshAreaM2=manifest.Geometry.LengthXM*manifest.Geometry.WidthYM,separatedMeshNodes=0,highestNodalUpliftM=-.001},
            sampledPerimeter=new[]{new{x=0d,y=0d,u3M=-.001,soilPressureRawKpa=-15d}}
        }).ToArray();
        string Report(bool solved)=>JsonSerializer.Serialize(new
        {
            status="MODEL_GENERATED",structuralDesign="NOT_CHECKED",inputSha256=hash,
            report=new{version="22.0.0",pid=33333,modelPath=path,modelUnit="kN,m,C",soilPressureUnit="kPa",
                spring=new{compressionOnlyDatabaseOption="Compression Only",stiffnessKnPerM3=manifest.Soil.StiffnessKnPerM3},
                panelCount=4,nodeCount=9,cases=mappings,
                checks=solved?new{analysisShellElements=4,caseResults=analysis}:null}
        },new JsonSerializerOptions(JsonSerializerDefaults.Web));
        SafeEvidence Check(string data,bool analyze,string? expected=null)
        {
            File.WriteAllText(Path.Combine(outDir,"QA-report.json"),data);
            return SafeGuiHandoff.Parse(data+Environment.NewLine,manifest,expected??hash,33333,analyze,outputRoot,request);
        }
        var result=Check(Report(true),true);
        if(result.Cases.Count!=2||result.Cases[0].UpwardKn!=400||result.Cases[0].ContactEstimate?.ContactAreaM2!=4||!result.Cases[0].SampledNoUplift.GetValueOrDefault()||
            Check(Report(false),false).Cases.Count!=0) throw new InvalidOperationException("Case evidence or model-only result failed.");
        Reject(()=>Check(Report(true),true,new string('0',64)));
        Reject(()=>Check(Report(false),true));
        Reject(()=>Check(Report(true),false));
        var wrongLoad=JsonNode.Parse(Report(false))!;
        wrongLoad["report"]!["cases"]![1]!["input"]!["momentAtBaseCenterKnM"]!["my"]=1234;
        Reject(()=>Check(wrongLoad.ToJsonString(),false));
        wrongLoad=JsonNode.Parse(Report(false))!;
        wrongLoad["report"]!["cases"]![0]!["input"]!["uniformAdditionalDownwardPressureKpa"]=999;
        Reject(()=>Check(wrongLoad.ToJsonString(),false));
        wrongLoad=JsonNode.Parse(Report(false))!;
        wrongLoad["report"]!["cases"]![0]!["input"]!["forceGlobalKn"]!.AsObject().Remove("fx");
        Reject(()=>Check(wrongLoad.ToJsonString(),false));
        var altered=JsonNode.Parse(Report(true))!;
        altered["report"]!["checks"]!["caseResults"]![0]!["status"]=3;
        Reject(()=>Check(altered.ToJsonString(),true));
        altered=JsonNode.Parse(Report(true))!;
        altered["report"]!["checks"]!["caseResults"]![0]!["baseReactionKn"]!["fz"]=410;
        Reject(()=>Check(altered.ToJsonString(),true));
        altered=JsonNode.Parse(Report(true))!;
        altered["report"]!["checks"]!["caseResults"]![0]!["sampledPerimeter"]![0]!["soilPressureRawKpa"]=1;
        Reject(()=>Check(altered.ToJsonString(),true));
        altered=JsonNode.Parse(Report(true))!;
        altered["report"]!["modelPath"]=Path.Combine(request,"OS_FOOTING_QA_NOT_FOR_CONSTRUCTION.FDB");
        Reject(()=>Check(altered.ToJsonString(),true));
        altered=JsonNode.Parse(Report(true))!;
        altered["report"]!["checks"]!["caseResults"]![0]!["contactEstimate"]!["gapAreaM2"]=1;
        Reject(()=>Check(altered.ToJsonString(),true));
        // Geometry closes but contradicts the explicit sampled no-uplift claim.
        altered=JsonNode.Parse(Report(true))!;
        altered["report"]!["checks"]!["caseResults"]![0]!["contactEstimate"]!["gapAreaM2"]=1;
        altered["report"]!["checks"]!["caseResults"]![0]!["contactEstimate"]!["contactAreaM2"]=3;
        altered["report"]!["checks"]!["caseResults"]![0]!["contactEstimate"]!["separatedMeshNodes"]=1;
        Reject(()=>Check(altered.ToJsonString(),true));
        File.WriteAllText(Path.Combine(dir,"safe-handoff-mock-test.txt"),"PASS exact one-use launch argv, Int64 ticks, mapped finished independent case evidence, model-only distinction; wrong hash/status/force/path, missing/unrequested results and tensile pressure failed closed. No SAFE process was launched.");
    }
    private static void Reject(Func<SafeEvidence> call)
    {
        try{_=call();}catch(InvalidOperationException){return;}
        throw new InvalidOperationException("Invalid SAFE evidence was accepted.");
    }
}
