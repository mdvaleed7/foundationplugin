using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FoundationDesigner.ETABS;

/// <summary>Offline grade-only export from the reviewed, fresh SAFE text file. Never imports or modifies a native model.</summary>
public static class SafeStripGradeText
{
    public sealed record Strip(string Id,string Layer,string StartPoint,string EndPoint,double StartLeftMm,double StartRightMm,double EndLeftMm,double EndRightMm,bool AutoWiden);
    public sealed record Request(string SourceSha256,string Material,double FyMpa,double FuMpa,Strip[] Strips);
    public sealed record Report(string Status,string OutputFile,string SourceSha256,string OutputSha256,int StripCount,double FyMpa,double FuMpa,bool AutomaticImportVerified);
    private const string Overwrites="CONCRETE SLAB DESIGN OVERWRITES - STRIP BASED";
    private const string Geometry="STRIP OBJECT CONNECTIVITY";
    private const string MaterialData="MATERIAL PROPERTIES - REBAR DATA";
    private static readonly Regex Head=new("^TABLE:[ \\t]+\"([^\"\\r\\n]+)\"[ \\t]*\\r?$",RegexOptions.Multiline|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    private static readonly Regex Cell=new("\\G[ \\t]+(?:\"(?<key>[^\"\\r\\n]+)\"|(?<key>[A-Za-z0-9?_.-]+))=(?<value>\"[^\"\\r\\n]*\"|[^ \\t\\r\\n\"]+)",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    private static void Need(bool valid,string diagnostic){if(!valid)throw new InvalidDataException(diagnostic);}
    private static double Numeric(string value)=>double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double d)&&double.IsFinite(d)?d:throw new InvalidDataException("Invalid finite numeric native field.");
    private static string Value(Group g)=>g.Value.Length>=2&&g.Value[0]=='"'?g.Value[1..^1]:g.Value;
    private static string Digest(ReadOnlySpan<byte> bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static string Get(Dictionary<string,Group> cells,string name)=>cells.TryGetValue(name,out var value)?Value(value):throw new InvalidDataException("Missing native field: "+name);
    private static bool SafeId(string? value)=>value is not null&&Regex.IsMatch(value,"^[A-Za-z][A-Za-z0-9_.-]{0,63}$",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private static void Exact(Dictionary<string,Group> cells,params string[] fields)=>Need(cells.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(fields),"Unknown or missing native row fields.");

    public static byte[] Transform(byte[] source,Request request)
    {
        Need(source.Length is >0 and <=32_000_000&&!source.AsSpan().Contains((byte)0)&&Digest(source)==request.SourceSha256,"Source size/encoding or reviewed SHA mismatch.");
        Need(SafeId(request.Material)&&request.FyMpa is 415 or 500&&double.IsFinite(request.FuMpa)&&request.FuMpa>=request.FyMpa&&request.Strips is { Length: >0 },"Invalid reviewed material or strip roster.");
        string text=Encoding.Latin1.GetString(source);
        var matches=Head.Matches(text).Cast<Match>().ToArray();
        var ranges=new Dictionary<string,(int start,int end)>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<matches.Length;i++){
            var m=matches[i];int e=i+1<matches.Length?matches[i+1].Index:text.Length;
            Need(ranges.TryAdd(m.Groups[1].Value,(m.Index+m.Length,e)),"Duplicate SAFE table.");
        }
        Need(!ranges.Keys.Any(k=>k.StartsWith("SLAB REBAR ",StringComparison.OrdinalIgnoreCase)),"Provided rebar requires a separate qualified path.");
        List<Dictionary<string,Group>> Parse(string name)
        {
            Need(ranges.TryGetValue(name,out var r),"Missing native table: "+name);
            var result=new List<Dictionary<string,Group>>();
            // Keep the global positions of value tokens. Regex matching on a substring would lose offsets.
            for(int at=r.start;at<r.end;){
                int nl=text.IndexOf('\n',at);
                int end=nl<0||nl>=r.end?r.end:nl;
                int start=at;at=end+1;
                if(string.IsNullOrWhiteSpace(text[start..end]))continue;
                if(text[start..end].Trim()=="END TABLE DATA"&&at>=r.end-2)continue;
                var row=new Dictionary<string,Group>(StringComparer.Ordinal);
                int pos=start;
                while(pos<end){
                    if(string.IsNullOrWhiteSpace(text[pos..end]))break;
                    var m=Cell.Match(text,pos);
                    Need(m.Success&&m.Index==pos&&m.Index+m.Length<=end&&row.TryAdd(m.Groups["key"].Value,m.Groups["value"]),"Malformed or duplicate native row field in "+name);
                    pos=m.Index+m.Length;
                }
                result.Add(row);
            }
            return result;
        }
        var program=Parse("PROGRAM CONTROL");
        Need(program.Count==1&&Get(program[0],"ProgramName")=="SAFE"&&Get(program[0],"Version")=="22.7.0"&&Get(program[0],"CurrUnits")=="N, mm, C"&&Get(program[0],"ConcSlbCode")=="IS 456:2000","Unsupported SAFE version, units or concrete design code.");
        var materials=Parse(MaterialData);
        var matNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in materials)Need(matNames.Add(Get(row,"Material")),"Duplicate rebar material.");
        var grade=materials.SingleOrDefault(row=>Get(row,"Material")==request.Material)??throw new InvalidDataException("Reviewed material is not present.");
        Need(Math.Abs(Numeric(Get(grade,"Fy"))-request.FyMpa)<1e-6&&Math.Abs(Numeric(Get(grade,"Fu"))-request.FuMpa)<1e-6,"Native numerical Fy/Fu do not match review.");
        var expected=new Dictionary<string,Strip>(StringComparer.Ordinal);
        foreach(var s in request.Strips)
            Need(SafeId(s.Id)&&SafeId(s.StartPoint)&&SafeId(s.EndPoint)&&s.StartPoint!=s.EndPoint&&s.Layer is "A" or "B"&&new[]{s.StartLeftMm,s.StartRightMm,s.EndLeftMm,s.EndRightMm}.All(x=>double.IsFinite(x)&&x>=0)&&s.StartLeftMm+s.StartRightMm>0&&s.EndLeftMm+s.EndRightMm>0&&expected.TryAdd(s.Id,s),"Invalid, underdefined or duplicate expected strip.");
        var geometry=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in Parse(Geometry)){
            Exact(row,"Name","Strip Start Point","Segment End Point","Start Width Left","Start Width Right","End Width Left","End Width Right","Auto Widen","Layer");
            string id=Get(row,"Name");var s=expected.GetValueOrDefault(id)??throw new InvalidDataException("Unexpected native strip geometry.");
            Need(geometry.Add(id)&&Get(row,"Layer")==s.Layer&&Get(row,"Strip Start Point")==s.StartPoint&&Get(row,"Segment End Point")==s.EndPoint&&Get(row,"Auto Widen")== (s.AutoWiden?"Yes":"No")&&Numeric(Get(row,"Start Width Left"))==s.StartLeftMm&&Numeric(Get(row,"Start Width Right"))==s.StartRightMm&&Numeric(Get(row,"End Width Left"))==s.EndLeftMm&&Numeric(Get(row,"End Width Right"))==s.EndRightMm,"Native strip geometry differs from review.");
        }
        Need(geometry.SetEquals(expected.Keys),"Missing native strip geometry.");
        var ids=new HashSet<string>(StringComparer.Ordinal);var edits=new List<Group>();
        foreach(var row in Parse(Overwrites)){
            Exact(row,"Strip Name","Strip Layer","Strip Design Type","Design?","Ignote PT?","Rebar Material","Cover Specification Type","LLRF");
            string id=Get(row,"Strip Name");var s=expected.GetValueOrDefault(id)??throw new InvalidDataException("Unexpected strip overwrite.");
            Need(ids.Add(id)&&Get(row,"Strip Layer")==s.Layer&&Get(row,"Design?")=="Yes"&&Get(row,"Strip Design Type")=="Column Strip"&&Get(row,"Cover Specification Type")=="From Preferences"&&matNames.Contains(Get(row,"Rebar Material")),"Strip overwrite differs from the supported reviewed scope.");
            if(Get(row,"Rebar Material")!=request.Material)edits.Add(row["Rebar Material"]);
        }
        Need(ids.SetEquals(expected.Keys)&&edits.Count>0,"Incomplete native overwrite roster or no grade change needed.");
        var output=new StringBuilder(text.Length+edits.Count*16);int offset=0;
        foreach(var token in edits){output.Append(text,offset,token.Index-offset).Append(request.Material);offset=token.Index+token.Length;}
        output.Append(text,offset,text.Length-offset);
        return Encoding.Latin1.GetBytes(output.ToString());
    }

    public static Report CreateNew(string sourceFile,string outputFile,Request request)
    {
        sourceFile=Path.GetFullPath(sourceFile);outputFile=Path.GetFullPath(outputFile);
        Need(!string.Equals(sourceFile,outputFile,StringComparison.OrdinalIgnoreCase)&&Path.GetExtension(outputFile).Equals(".f2k",StringComparison.OrdinalIgnoreCase),"Distinct new .f2k output required.");
        Need(new FileInfo(sourceFile).Length is >0 and <=32_000_000,"Source file size out of bounds.");
        byte[] input=File.ReadAllBytes(sourceFile);
        byte[] output=Transform(input,request);
        using(var file=new FileStream(outputFile,FileMode.CreateNew,FileAccess.Write,FileShare.None)){file.Write(output);file.Flush(true);}
        return new("GRADE_ONLY_TEXT_CREATED_MANUAL_NEW_MODEL_IMPORT_REQUIRED",outputFile,Digest(input),Digest(output),request.Strips.Length,request.FyMpa,request.FuMpa,false);
    }
}
