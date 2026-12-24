using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace FoundationDesigner.ETABS;

/// <summary>Offline qualification of the exact native demand archive; never evaluates provided-steel adequacy.</summary>
public static class SafeRaftDemandArchive
{
    public sealed record Strip(string Name,string Layer);
    public sealed record Column(string Point,double Xmm,double Ymm);
    public sealed record Review(string ArchiveSha256,string MetadataSha256,string ModelPath,string StrengthCombo,
        Strip[] Strips,Column[] Columns,int DetailedStations,int SummaryStations,int SpanRows);
    public sealed record StripDemand(string Layer,int Stations,int DistinctStrips,double MaxTopMomentRequiredMm2,double MaxBottomMomentRequiredMm2,
        double MaxTopMinimumMm2,double MaxBottomMinimumMm2,double MaxTopEnvelopeMm2,double MaxBottomEnvelopeMm2,
        double MaxNativeIntegratedShearKn,string[] NativeStatuses,string LocalOneWayShear);
    public sealed record PunchingDemand(string Point,double Xmm,double Ymm,string NativeLocation,string NativeStatus,string Combo,double NativeRatio,
        double VuKn,double DepthMm,double PerimeterMm,double MaxStressMpa,double CapacityStressMpa,double NativeMu2KnM,double NativeMu3KnM,
        double NativeUnbalancedMu2KnM,double NativeUnbalancedMu3KnM,double GammaV2,double GammaV3,string NativeReinforcementType,string IndependentStatus);
    public sealed record Report(string Status,string ArchiveSha256,string MetadataSha256,string StrengthCombo,int DetailedStations,int SummaryStations,int SpanRows,
        int NativeTypedSummaryStations,StripDemand[] Strips,PunchingDemand[] Punching,string ActualProvidedSteel,string IndependentPunching,string LocalOneWayShear,string CrackWidth,string OverallDesign);

    static void Need(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
    static string Sha(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    static byte[] Read(string file){Need(new FileInfo(file).Length is >0 and <=32_000_000,"Archive file exceeds scope.");return File.ReadAllBytes(file);}
    static string Text(JsonElement v)=>v.ValueKind==JsonValueKind.String?v.GetString()!:v.ValueKind==JsonValueKind.Null?"":throw new InvalidDataException("Native table cell is not text.");
    static string Value(Dictionary<string,string> row,string key)=>row.TryGetValue(key,out var x)?x:throw new InvalidDataException("Unknown output field "+key);
    static double Num(Dictionary<string,string> row,string key)=>double.TryParse(Value(row,key),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)&&double.IsFinite(n)?n:throw new InvalidDataException("Missing/nonfinite output "+key);
    static double Nonnegative(Dictionary<string,string> row,string key){double n=Num(row,key);Need(n>=0,"Negative reinforcement/stress field "+key);return n;}
    public static Report ReadReviewed(string archive,string metadata,Review review)=>Verify(Read(archive),Read(metadata),review);
    public static Report Verify(byte[] raw,byte[] metadata,Review review)
    {
        Need(Sha(raw)==review.ArchiveSha256&&Sha(metadata)==review.MetadataSha256,"Native archives do not match reviewed hashes.");
        Need(!string.IsNullOrWhiteSpace(review.ModelPath)&&!string.IsNullOrWhiteSpace(review.StrengthCombo)&&review.Strips.Length>0&&review.Columns.Length>0&&review.DetailedStations>0&&review.SummaryStations>0&&review.SpanRows>0,"Reviewed exact model/combination and result roster required.");
        var expected=review.Strips.ToDictionary(x=>x.Name,x=>x.Layer,StringComparer.Ordinal);
        Need(expected.Values.All(x=>x is "A" or "B")&&expected.Values.ToHashSet().SetEquals(["A","B"]),"Both reviewed strip directions required.");
        var col=review.Columns.ToDictionary(c=>c.Point,StringComparer.Ordinal);
        Need(col.Values.All(c=>!string.IsNullOrWhiteSpace(c.Point)&&double.IsFinite(c.Xmm)&&double.IsFinite(c.Ymm)),"Invalid reviewed punching point.");
        using var doc=JsonDocument.Parse(raw);using var md=JsonDocument.Parse(metadata);
        var root=doc.RootElement;
        Need(Text(root.GetProperty("path"))==review.ModelPath&&root.GetProperty("startDesignRc").GetInt32()==0&&root.GetProperty("observationsOnly").GetBoolean(),"Wrong model or incomplete native design attempt.");
        var tables=root.GetProperty("tables").EnumerateArray().ToDictionary(x=>Text(x.GetProperty("k")),StringComparer.Ordinal);
        var units=md.RootElement.GetProperty("fieldUnits").EnumerateArray().ToDictionary(x=>Text(x.GetProperty("key")),StringComparer.Ordinal);
        const string punchKey="Concrete Slab Design - Punching Shear Data";
        const string detailKey="Concrete Slab Design - Flexure and Shear Data";
        const string summaryKey="Concrete Slab Design Summary - Flexure and Shear Data";
        void CheckUnits(string name,params (string key,string expectedUnit)[] fields){
            var map=units[name].GetProperty("fields").EnumerateArray().ToDictionary(x=>Text(x.GetProperty("key")),x=>Text(x.GetProperty("unit")),StringComparer.Ordinal);
            Need(fields.All(f=>map.TryGetValue(f.key,out var unit)&&unit==f.expectedUnit),"Unverified archived native units for "+name);
        }
        CheckUnits(punchKey,("Vu","N"),("Depth","mm"),("Perimeter","mm"),("ShrStrMax","MPa"),("ShrStrCap","MPa"),("Mu2","N-mm"),("Mu3","N-mm"),("UnbalMu2","N-mm"),("UnbalMu3","N-mm"));
        foreach(string k in new[]{detailKey,summaryKey})CheckUnits(k,("FTopArea","mm2"),("FBotArea","mm2"),("FTopAMin","mm2"),("FBotAMin","mm2"),("VForce","N"));
        Dictionary<string,string>[] Rows(string key,int n){
            var t=tables[key];var f=t.GetProperty("f").EnumerateArray().Select(Text).ToArray();var d=t.GetProperty("d").EnumerateArray().Select(Text).ToArray();
            Need(t.GetProperty("rc").GetInt32()==0&&t.GetProperty("n").GetInt32()==n&&f.Length>0&&f.Distinct(StringComparer.Ordinal).Count()==f.Length&&(long)n*f.Length==d.LongLength,"Native table incomplete or malformed: "+key);
            return Enumerable.Range(0,n).Select(i=>f.Select((x,j)=>(x,d[i*f.Length+j])).ToDictionary(x=>x.x,x=>x.Item2,StringComparer.Ordinal)).ToArray();
        }
        var sel=Rows("Concrete Slab Design Load Combination Data",1)[0];
        Need(Value(sel,"ComboType")=="Strength"&&Value(sel,"ComboName")==review.StrengthCombo,"Unexpected or additional selected native design combination.");
        void CheckStrips(Dictionary<string,string>[] rows){
            Need(rows.Select(r=>Value(r,"StripObject")).ToHashSet(StringComparer.Ordinal).SetEquals(expected.Keys),"Native output does not contain every reviewed strip.");
            foreach(var r in rows){
                Need(Value(r,"Layer")==expected[Value(r,"StripObject")]&&!string.IsNullOrWhiteSpace(Value(r,"Status")),"Wrong native strip direction/status.");
                foreach(var p in new[]{("FTopCombo","FTopMoment"),("FBotCombo","FBotMoment"),("VCombo","VForce")}){
                    var combo=Value(r,p.Item1);
                    Need(combo==review.StrengthCombo||(combo==""&&Num(r,p.Item2)==0),"Unreviewed native demand combination or missing attribution.");
                }
                foreach(var f in new[]{"FTopArea","FBotArea","FTopAMin","FBotAMin"})_ = Nonnegative(r,f);
            }
        }
        var detail=Rows(detailKey,review.DetailedStations);CheckStrips(detail);
        Need(detail.Select(r=>(Value(r,"StripObject"),Num(r,"Station"),Num(r,"GlobalX"),Num(r,"GlobalY"))).Distinct().Count()==detail.Length,"Duplicate native station identity.");
        var summaries=Rows(summaryKey,review.SummaryStations);CheckStrips(summaries);
        var spans=Rows("Concrete Slab Design Summary - Span Definition Data",review.SpanRows);
        Need(spans.Select(r=>Value(r,"StripObject")).ToHashSet(StringComparer.Ordinal).SetEquals(expected.Keys),"Span roster incomplete.");
        var typed=root.GetProperty("typedStripSummary");
        Need(typed.GetProperty("rc").GetInt32()==0&&typed.GetProperty("rows").GetInt32()==summaries.Length&&typed.GetProperty("rectangular").GetBoolean(),"Independent typed strip summary unavailable.");
        var fs=typed.GetProperty("fields").EnumerateArray().Select(Text).ToList();
        var values=typed.GetProperty("columns").EnumerateArray().ToArray();
        int nIx=fs.IndexOf("DesignStripName"),lIx=fs.IndexOf("Layer");
        Need(values.Length==fs.Count&&nIx>=0&&lIx>=0&&values.All(x=>x.GetArrayLength()==summaries.Length),"Typed strip summary malformed.");
        Need(values[nIx].EnumerateArray().Select(Text).ToHashSet(StringComparer.Ordinal).SetEquals(expected.Keys),"Typed strip summary roster incomplete.");
        for(int i=0;i<summaries.Length;i++)Need(expected[Text(values[nIx][i])]==Text(values[lIx][i]),"Typed summary layer disagrees.");
        var st=detail.GroupBy(r=>Value(r,"Layer")).OrderBy(g=>g.Key).Select(g=>new StripDemand(g.Key,g.Count(),g.Select(r=>Value(r,"StripObject")).Distinct().Count(),
            g.Max(r=>Nonnegative(r,"FTopArea")),g.Max(r=>Nonnegative(r,"FBotArea")),g.Max(r=>Nonnegative(r,"FTopAMin")),g.Max(r=>Nonnegative(r,"FBotAMin")),
            g.Max(r=>Math.Max(Nonnegative(r,"FTopArea"),Nonnegative(r,"FTopAMin"))),g.Max(r=>Math.Max(Nonnegative(r,"FBotArea"),Nonnegative(r,"FBotAMin"))),
            g.Max(r=>Math.Abs(Num(r,"VForce")))/1000,g.Select(r=>Value(r,"Status")).Distinct().Order().ToArray(),"NOT_CHECKED_NATIVE_STRIP_FORCE_IS_NOT_FINITE_FACE_PLUS_D_SECTION")).ToArray();
        var punching=Rows(punchKey,col.Count);
        Need(punching.Select(r=>Value(r,"Point")).Distinct(StringComparer.Ordinal).Count()==col.Count&&punching.Select(r=>Value(r,"Point")).ToHashSet(StringComparer.Ordinal).SetEquals(col.Keys),"Incomplete, unexpected, or duplicate punching rows.");
        var p=punching.Select(r=>{
            var c=col[Value(r,"Point")];double x=Num(r,"GlobalX"),y=Num(r,"GlobalY");string loc=Value(r,"Location"),status=Value(r,"Status");
            Need(x==c.Xmm&&y==c.Ymm&&Value(r,"Combo")==review.StrengthCombo&&loc is "Interior" or "Edge" or "Corner"&&!string.IsNullOrWhiteSpace(status),"Punching demand identity mismatch.");
            double d=Num(r,"Depth"),b0=Num(r,"Perimeter"),cap=Nonnegative(r,"ShrStrCap"),g2=Nonnegative(r,"Gamma_v2"),g3=Nonnegative(r,"Gamma_v3");
            Need(d>0&&b0>0&&cap>0&&g2<=1&&g3<=1,"Invalid native punching geometry or transfer coefficients.");
            return new PunchingDemand(c.Point,x,y,loc,status,review.StrengthCombo,Nonnegative(r,"Ratio"),Num(r,"Vu")/1000,d,b0,Nonnegative(r,"ShrStrMax"),cap,
                Num(r,"Mu2")/1e6,Num(r,"Mu3")/1e6,Num(r,"UnbalMu2")/1e6,Num(r,"UnbalMu3")/1e6,g2,g3,Value(r,"ReinfType"),"NOT_CHECKED_INDEPENDENT_GEOMETRY_AND_DEMAND");
        }).ToArray();
        return new("NATIVE_DEMAND_OBSERVED_ONLY",review.ArchiveSha256,review.MetadataSha256,review.StrengthCombo,detail.Length,summaries.Length,spans.Length,summaries.Length,
            st,p,"NOT_CHECKED_NATIVE_REQUIRED_AREAS_DO_NOT_VERIFY_PROVIDED_STEEL","NOT_CHECKED","NOT_CHECKED","NOT_CHECKED","NOT_CHECKED");
    }
}
