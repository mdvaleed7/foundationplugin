using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FoundationDesigner.ETABS;

namespace FoundationDesigner.EtabsFootingGui;

internal sealed record OwnedSafe22(int Pid,long UtcStartTicks,string Exe)
{
    internal static readonly string ExpectedExe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Computers and Structures","SAFE 22","SAFE.exe");
    internal static OwnedSafe22 OpenNew()
    {
        if(!File.Exists(ExpectedExe)) throw new InvalidOperationException("Installed SAFE 22 at the qualified location is required.");
        // The dedicated new instance is explicitly visible for the user's blank-model inspection.
        using var process=Process.Start(new ProcessStartInfo(ExpectedExe){UseShellExecute=false})
            ?? throw new InvalidOperationException("SAFE did not return a new process.");
        var owned=new OwnedSafe22(process.Id,process.StartTime.ToUniversalTime().Ticks,ExpectedExe);
        owned.Verify();
        return owned;
    }
    internal void Verify()
    {
        using var process=Process.GetProcessById(Pid);
        if(process.HasExited||process.StartTime.ToUniversalTime().Ticks!=UtcStartTicks||
            !string.Equals(process.MainModule?.FileName,ExpectedExe,StringComparison.OrdinalIgnoreCase)||
            !string.Equals(Exe,ExpectedExe,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The dedicated SAFE 22 process identity did not match. Existing sessions will not be used.");
    }
}

internal sealed record SafeContactEstimate(double ContactAreaM2,double GapAreaM2,double MeshAreaM2,int SeparatedMeshNodes,double HighestNodalUpliftM);
internal sealed record SafeCaseEvidence(string Combination,string LimitState,string SafeCase,int PressureRows,
    double UpwardKn,double ReactionMxKnM,double ReactionMyKnM,double PeakKpa,double MinKpa,double MaxEdgeUpM,
    double CenterU3M,bool? SampledNoUplift,int GapWitnessCount,string ContactGapWitness,SafeContactEstimate? ContactEstimate);
internal sealed record SafeEvidence(string ModelPath,string ModelSha256,int Panels,int Nodes,IReadOnlyList<SafeCaseEvidence> Cases);

internal static class SafeGuiHandoff
{
    // Pin only the separately provenance-verified net10 Windows x64 generator.
    internal const string ApprovedGeneratorSha256="9627B2B71B0F3AC6CF476980DD7792619CB0576593EAC0EB52C273C181E82AC1";
    internal static string QaRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OptiStruct-SAFE-FOOTING-QA");
    internal static string ManifestJson(SafeFoundationHandoff.Manifest m) =>
        JsonSerializer.Serialize(m,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true});
    internal static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal static string[] Arguments(string path,OwnedSafe22 owned,bool analyze) =>
        new[]{"--generate",path,owned.Pid.ToString(CultureInfo.InvariantCulture),owned.UtcStartTicks.ToString(CultureInfo.InvariantCulture)}
            .Concat(analyze?new[]{"--analyze"}:Array.Empty<string>()).ToArray();

    internal static async Task<SafeEvidence> RunAsync(string exe,OwnedSafe22 owned,SafeFoundationHandoff.Manifest manifest,bool analyze)
    {
        owned.Verify();
        string binary=Path.GetFullPath(exe);
        if(!string.Equals(Path.GetExtension(binary),".exe",StringComparison.OrdinalIgnoreCase)||
            !File.Exists(binary)||(File.GetAttributes(binary)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidOperationException("Choose the qualified local SAFE generator executable.");
        using var pin=File.Open(binary,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(!string.Equals(Convert.ToHexString(SHA256.HashData(pin)),ApprovedGeneratorSha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Generator SHA-256 did not match this window's qualified build; no process started.");
        string manifestJson=ManifestJson(manifest);
        string inputRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OptiStruct-SAFE-HANDOFFS");
        Directory.CreateDirectory(inputRoot);
        if((File.GetAttributes(inputRoot)&FileAttributes.ReparsePoint)!=0)throw new IOException("Refusing linked handoff directory.");
        string runFolder=Path.Combine(inputRoot,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(runFolder);
        string request=Path.Combine(runFolder,"manifest.json");
        using(var f=new FileStream(request,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            var bytes=Encoding.UTF8.GetBytes(manifestJson); f.Write(bytes);
        }
        owned.Verify();
        var info=new ProcessStartInfo(binary){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            WorkingDirectory=Path.GetDirectoryName(binary)!};
        foreach(string arg in Arguments(request,owned,analyze)) info.ArgumentList.Add(arg);
        using var child=Process.Start(info)??throw new InvalidOperationException("SAFE generator did not launch.");
        var standard=child.StandardOutput.ReadToEndAsync();
        var errors=child.StandardError.ReadToEndAsync();
        await child.WaitForExitAsync().ConfigureAwait(false);
        string stdout=await standard.ConfigureAwait(false),stderr=await errors.ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(runFolder,"result.txt"),stdout).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(runFolder,"error.txt"),stderr).ConfigureAwait(false);
        if(child.ExitCode!=0) throw new InvalidOperationException($"Generator exit {child.ExitCode}; {stderr.Trim().Take(600).AsString()} A new FDB may have been saved before verification stopped. Do not treat it as verified.");
        var report=Parse(stdout,manifest,Hash(manifestJson),owned.Pid,analyze,QaRoot,runFolder);
        return report;
    }

    internal static SafeEvidence Parse(string json,SafeFoundationHandoff.Manifest input,string inputHash,int pid,bool analyze,
        string outputRoot,string requestFolder)
    {
        using var document=JsonDocument.Parse(json);
        var top=document.RootElement;
        Need(Str(top,"status")=="MODEL_GENERATED"&&Str(top,"structuralDesign")=="NOT_CHECKED"&&
            string.Equals(Str(top,"inputSha256"),inputHash,StringComparison.OrdinalIgnoreCase),"Unexpected generator status or manifest identity.");
        var r=Property(top,"report");
        Need(Integer(r,"pid")==pid&&Str(r,"version").StartsWith("22.",StringComparison.Ordinal)&&
            Str(r,"modelUnit")=="kN,m,C"&&Str(r,"soilPressureUnit")=="kPa","Unexpected SAFE process, version or reported units.");
        string file=Path.GetFullPath(Str(r,"modelPath")),root=Path.GetFullPath(outputRoot);
        string child=Path.GetDirectoryName(file)!;
        Need(string.Equals(Path.GetDirectoryName(child),root,StringComparison.OrdinalIgnoreCase)&&
            string.Equals(Path.GetFileName(file),"OS_FOOTING_QA_NOT_FOR_CONSTRUCTION.FDB",StringComparison.Ordinal)&&
            !string.Equals(child,requestFolder,StringComparison.OrdinalIgnoreCase)&&File.Exists(file)&&new FileInfo(file).Length>0,
            "Generator did not return the expected new isolated model path.");
        foreach(var item in new[]{root,child,file})Need((File.GetAttributes(item)&FileAttributes.ReparsePoint)==0,"Linked model output path rejected.");
        string disk=Path.Combine(child,"QA-report.json");
        Need(File.Exists(disk)&&(File.GetAttributes(disk)&FileAttributes.ReparsePoint)==0&&
            File.ReadAllText(disk)==json.TrimEnd('\r','\n'),"On-disk SAFE report did not corroborate completion.");
        var spring=Property(r,"spring");
        Need(Str(spring,"compressionOnlyDatabaseOption")=="Compression Only"&&
            Near(Number(spring,"stiffnessKnPerM3"),input.Soil.StiffnessKnPerM3),"No verified no-tension spring match.");
        int panels=Integer(r,"panelCount"),nodes=Integer(r,"nodeCount");
        Need(panels>0&&nodes>0,"No verified staged geometry.");
        var all=Property(r,"cases").EnumerateArray().ToArray();
        var caseMap=new Dictionary<string,SafeFoundationHandoff.Case>(StringComparer.Ordinal);
        Need(all.Length==input.IndependentCases.Count,"Unexpected SAFE case count.");
        foreach(var current in all)
        {
            var mapped=Property(current,"input");
            var original=input.IndependentCases.SingleOrDefault(c=>c.Name==Str(mapped,"name")&&c.LimitState==Str(mapped,"limitState"));
            // Match all signed loads and both reference moments, not merely case name and factor.
            // This must hold even for a generate-only request without calculated equilibrium.
            foreach(string key in new[]{"fx","fy","fz"}) _=Number(Property(mapped,"forceGlobalKn"),key);
            foreach(string moment in new[]{"momentAtSourceJointKnM","momentAtBaseCenterKnM"})
                foreach(string key in new[]{"mx","my","mz"}) _=Number(Property(mapped,moment),key);
            _=Number(mapped,"uniformAdditionalDownwardPressureKpa");
            var echoed=mapped.Deserialize<SafeFoundationHandoff.Case>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Need(original is not null&&echoed==original&&Number(mapped,"factor")==1&&Property(mapped,"alreadyCombined").GetBoolean(),
                "Unverified independent factor-one case mapping or signed load/pressure echo.");
            Need(caseMap.TryAdd(Str(current,"safeCase"),original!),"Duplicate native SAFE case.");
        }
        Need(caseMap.Values.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()==input.IndependentCases.Count,"Missing source case mapping.");
        var checks=Property(r,"checks");
        var cases=new List<SafeCaseEvidence>();
        if(!analyze) Need(checks.ValueKind==JsonValueKind.Null,"Unrequested SAFE analysis output.");
        else
        {
            Need(checks.ValueKind==JsonValueKind.Object&&Integer(checks,"analysisShellElements")>0,"No verified native analysis coverage.");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var e in Property(checks,"caseResults").EnumerateArray())
            {
                string name=Str(e,"safeCase");
                Need(seen.Add(name)&&caseMap.ContainsKey(name)&&Integer(e,"status")==4&&Property(e,"equilibrium").GetBoolean(),
                    "Native nonlinear result missing, ambiguous, incomplete or unequilibrated.");
                var c=caseMap[name];var f=Property(e,"baseReactionKn");var m=Property(e,"baseMomentsAtBearingCenterKnM");
                double vertical=Number(f,"fz"),mx=Number(m,"mx"),my=Number(m,"my");
                double expected=-c.ForceGlobalKn.Fz+c.UniformAdditionalDownwardPressureKpa*input.Geometry.LengthXM*input.Geometry.WidthYM;
                double fTol=Math.Max(.02,.005*expected);
                double mTol=Math.Max(.03,.005*Math.Max(Math.Abs(c.MomentAtBaseCenterKnM.Mx),Math.Abs(c.MomentAtBaseCenterKnM.My)));
                Need(expected>0&&Closes(vertical,expected,fTol)&&Closes(mx,-c.MomentAtBaseCenterKnM.Mx,mTol)&&Closes(my,-c.MomentAtBaseCenterKnM.My,mTol)&&
                    Closes(Number(f,"fx"),-c.ForceGlobalKn.Fx,fTol)&&Closes(Number(f,"fy"),-c.ForceGlobalKn.Fy,fTol)&&Closes(Number(m,"mz"),-c.MomentAtBaseCenterKnM.Mz,mTol),
                    "Signed native SAFE equilibrium mismatched staged inputs.");
                double peak=Number(e,"peakCompressionKpa"),min=Number(e,"minimumCompressionKpa"),up=Number(e,"maxEdgeUpliftM");
                int count=Integer(e,"pressureRows"),gap=Integer(e,"contactGapWitnessCount");
                var perimeter=Property(e,"sampledPerimeter").EnumerateArray().ToArray();
                Need(count>0&&min>=0&&peak>=min&&perimeter.Length>0&&gap>=0&&gap<=perimeter.Length,"Invalid sampled bearing evidence.");
                foreach(var pt in perimeter){_=Number(pt,"x");_=Number(pt,"y");_=Number(pt,"u3M"); Need(Number(pt,"soilPressureRawKpa")<=Math.Max(1e-6,peak*1e-5),"Tensile soil sample; verification rejected.");}
                bool? no=Property(e,"sampledNoUplift").ValueKind==JsonValueKind.Null?null:Property(e,"sampledNoUplift").GetBoolean();
                if(c.LimitState=="SLS"&&input.Soil.NoUpliftRequiredAtSls) Need(no.HasValue,"SLS no-uplift result was not checked.");
                Need(no!=true||gap==0&&min>0&&up<=1e-6,"Contradictory sampled no-uplift evidence.");
                SafeContactEstimate? estimate=null;
                if(e.TryGetProperty("contactEstimate",out var est)&&est.ValueKind!=JsonValueKind.Null)
                {
                    double contact=Number(est,"contactAreaM2"),gapArea=Number(est,"gapAreaM2"),mesh=Number(est,"meshAreaM2");
                    int separated=Integer(est,"separatedMeshNodes");
                    Need(mesh>0&&contact>=0&&gapArea>=0&&separated>=0&&Closes(contact+gapArea,mesh,1e-5*Math.Max(1,mesh))&&
                        Closes(mesh,input.Geometry.LengthXM*input.Geometry.WidthYM,1e-4*Math.Max(1,mesh)),
                        "The estimated contact/gap areas did not close against the model footprint.");
                    double highest=Number(est,"highestNodalUpliftM");
                    Need(no!=true||(separated==0&&gapArea<=1e-8*Math.Max(1,mesh)&&highest<=1e-6),
                        "Contradictory no-uplift sample and estimated full-mesh gap evidence.");
                    estimate=new(contact,gapArea,mesh,separated,highest);
                }
                cases.Add(new(c.Name,c.LimitState,name,count,vertical,mx,my,peak,min,up,Number(e,"centerU3M"),no,gap,Str(e,"contactGapWitness"),estimate));
            }
            Need(cases.Count==input.IndependentCases.Count,"Native analysis did not verify every requested case.");
        }
        using var stream=File.OpenRead(file);
        return new(file,Convert.ToHexString(SHA256.HashData(stream)),panels,nodes,cases.AsReadOnly());
    }
    private static string AsString(this IEnumerable<char> chars)=>new(chars.ToArray());
    private static bool Closes(double a,double b,double tolerance)=>Math.Abs(a-b)<=tolerance;
    private static bool Near(double a,double b)=>Math.Abs(a-b)<=1e-5*Math.Max(1,Math.Abs(b));
    private static JsonElement Property(JsonElement e,string key)=>e.TryGetProperty(key,out var value)?value:throw new InvalidOperationException("SAFE report field missing: "+key);
    private static string Str(JsonElement e,string key)=>Property(e,key).GetString()??throw new InvalidOperationException("Invalid SAFE report text: "+key);
    private static int Integer(JsonElement e,string key)=>Property(e,key).GetInt32();
    private static double Number(JsonElement e,string key)
    {
        double value=Property(e,key).GetDouble();
        Need(double.IsFinite(value),"Nonfinite SAFE result field: "+key);
        return value;
    }
    private static void Need(bool condition,string message)
    {
        if(!condition) throw new InvalidOperationException(message);
    }
}
