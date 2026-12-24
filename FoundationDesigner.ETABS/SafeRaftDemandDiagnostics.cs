using System.Security.Cryptography;
using System.Text.Json;

namespace FoundationDesigner.ETABS;

/// <summary>Independent demand diagnostics only. No local shear, provided reinforcement or punching capacity acceptance.</summary>
public static class SafeRaftDemandDiagnostics
{
    public sealed record FullWidthReview(string ArchiveSha256,string[] Cases,int CoarseElements,int RefinedElements,int StationsPerCase);
    public sealed record WidthStation(string Case,string Axis,double StationM,double CoarseNetKn,double RefinedNetKn,double DifferenceKn,double LimitKn,string ExternalDemandStatus,string LocalDesign);
    public sealed record FullWidthReport(string Scope,string ArchiveSha256,int Converged,int Held,WidthStation[] Stations,string FiniteBandShear,string Capacity);
    public sealed record ExplicitPoint(string Point,double X1RelativeMm,double Y1RelativeMm,double X2RelativeMm,double Y2RelativeMm,double X3RelativeMm,double Y3RelativeMm,double X4RelativeMm,double Y4RelativeMm,int NullSegment,double DepthMm);
    public sealed record C2Review(SafeRaftDemandArchive.Review Automatic,SafeRaftDemandArchive.Review Explicit,ExplicitPoint Perimeter,
        string IndependentEvidenceSha256);
    public sealed record C2Report(string What,string Point,double ExplicitLengthMm,double NativeAutoVuKn,double NativeExplicitVuKn,double SameMeshNativeChangeKn,
        double IndependentGeometricVuKn,double AbsoluteDifferenceKn,double RelativeDifference,double ComparedLimit,string IndependentEvidenceSha256,double IndependentMxKnM,double IndependentMyKnM,double NativeMu2KnM,double NativeMu3KnM,
        string IndependentDemandStatus,string MeshConvergence,string PunchingDesign);
    static void Need(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
    static bool Near(double x,double y,double tolerance)=>double.IsFinite(x)&&double.IsFinite(y)&&Math.Abs(x-y)<=tolerance;
    static bool Hash(string x)=>x.Length==64&&x.All(Uri.IsHexDigit);
    static string Sha(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    static double Fin(JsonElement e,string field){var d=e.GetProperty(field).GetDouble();Need(double.IsFinite(d),"Nonfinite field "+field);return d;}
    static string Text(JsonElement e,string field)=>e.GetProperty(field).GetString()??throw new InvalidDataException("Missing field "+field);
    static byte[] Read(string path){Need(new FileInfo(path).Length is >0 and <=32_000_000,"Diagnostic archive size out of scope.");return File.ReadAllBytes(path);}

    public static FullWidthReport ReadFullWidth(string path,FullWidthReview q)=>VerifyFullWidth(Read(path),q);
    public static FullWidthReport VerifyFullWidth(byte[] bytes,FullWidthReview q)
    {
        Need(Sha(bytes)==q.ArchiveSha256&&q.CoarseElements>0&&q.RefinedElements>q.CoarseElements&&q.StationsPerCase>0&&q.Cases.Length>0&&q.Cases.Distinct(StringComparer.Ordinal).Count()==q.Cases.Length,"Unreviewed full-width archive/mesh/case scope.");
        using var doc=JsonDocument.Parse(bytes);
        var root=doc.RootElement;
        Need(Text(root,"scope").Contains("full-width vertical free-body external demand diagnostic only",StringComparison.Ordinal),"Unknown external demand archive scope.");
        var results=new Dictionary<(string Case,string Axis,double Station,int Mesh),double>();
        foreach(var e in root.GetProperty("rows").EnumerateArray()){
            string c=Text(e,"case"),a=Text(e,"axis");int mesh=e.GetProperty("mesh").GetInt32();double station=Fin(e,"station");
            double area=Fin(e,"areaL"),soil=Fin(e,"soilL"),down=Fin(e,"downL"),l=Fin(e,"netL"),r=Fin(e,"netR"),close=Fin(e,"closure");
            Need(q.Cases.Contains(c)&&a is "X" or "Y"&&(mesh==q.CoarseElements||mesh==q.RefinedElements)&&area>0&&soil>=0&&down>=0&&
                Near(l,down-soil,0.000003)&&Near(close,l+r,0.000003)&&Math.Abs(close)<=0.05&&results.TryAdd((c,a,station,mesh),l),
                "Invalid/duplicate full-width free-body row or failed closure.");
        }
        int expected=q.StationsPerCase*q.Cases.Length;
        Need(results.Count==2*expected&&q.Cases.All(c=>results.Keys.Count(k=>k.Case==c&&k.Mesh==q.CoarseElements)==q.StationsPerCase),"Missing/partial station roster.");
        var output=new List<WidthStation>();
        foreach(var item in results.Where(x=>x.Key.Mesh==q.CoarseElements)){
            var k=item.Key;
            Need(results.TryGetValue((k.Case,k.Axis,k.Station,q.RefinedElements),out var refined),"Missing paired refined result.");
            double coarse=item.Value,delta=Math.Abs(coarse-refined),limit=Math.Max(.01,.01*Math.Max(Math.Abs(coarse),Math.Abs(refined)));
            output.Add(new(k.Case,k.Axis,k.Station,coarse,refined,delta,limit,delta<=limit?"FULL_WIDTH_EXTERNAL_DEMAND_CONVERGED_ONLY":"NOT_CHECKED_CONVERGENCE","NOT_CHECKED"));
        }
        var published=root.GetProperty("comparison").EnumerateArray().ToArray();
        Need(published.Length==output.Count,"Published comparison roster incomplete.");
        foreach(var row in output){
            var matches=published.Where(x=>Text(x,"case")==row.Case&&Text(x,"axis")==row.Axis&&Fin(x,"station")==row.StationM).ToArray();
            Need(matches.Length==1&&Near(Fin(matches[0],"coarseNetKn"),row.CoarseNetKn,1e-9)&&Near(Fin(matches[0],"refinedNetKn"),row.RefinedNetKn,1e-9)&&
                Near(Fin(matches[0],"deltaKn"),row.DifferenceKn,1e-9)&&Near(Fin(matches[0],"limitKn"),row.LimitKn,1e-9)&&Text(matches[0],"status")==row.ExternalDemandStatus&&Text(matches[0],"localDesign")=="NOT_CHECKED","Archived external comparison does not reproduce.");
        }
        int converged=output.Count(x=>x.ExternalDemandStatus=="FULL_WIDTH_EXTERNAL_DEMAND_CONVERGED_ONLY");
        return new("FULL_WIDTH_EXTERNAL_VERTICAL_FREE_BODY_ONLY",q.ArchiveSha256,converged,output.Count-converged,output.ToArray(),"NOT_CHECKED","NOT_CHECKED");
    }

    public static C2Report ReadC2(string autoRaw,string autoUnits,string explicitRaw,string explicitUnits,string independentEvidence,C2Review q)
        =>VerifyC2(Read(autoRaw),Read(autoUnits),Read(explicitRaw),Read(explicitUnits),Read(independentEvidence),q);
    public static C2Report VerifyC2(byte[] autoRaw,byte[] autoUnits,byte[] explicitRaw,byte[] explicitUnits,byte[] independentEvidence,C2Review q)
    {
        var a=SafeRaftDemandArchive.Verify(autoRaw,autoUnits,q.Automatic);var b=SafeRaftDemandArchive.Verify(explicitRaw,explicitUnits,q.Explicit);
        var pt=q.Perimeter;
        Need(a.StrengthCombo==b.StrengthCombo&&a.DetailedStations==b.DetailedStations&&a.SummaryStations==b.SummaryStations&&a.SpanRows==b.SpanRows&&
            a.Strips.Length==b.Strips.Length&&a.Strips.Zip(b.Strips).All(pair=>pair.First.Layer==pair.Second.Layer&&pair.First.Stations==pair.Second.Stations&&pair.First.DistinctStrips==pair.Second.DistinctStrips&&pair.First.MaxTopMomentRequiredMm2==pair.Second.MaxTopMomentRequiredMm2&&pair.First.MaxBottomMomentRequiredMm2==pair.Second.MaxBottomMomentRequiredMm2&&pair.First.MaxTopMinimumMm2==pair.Second.MaxTopMinimumMm2&&pair.First.MaxBottomMinimumMm2==pair.Second.MaxBottomMinimumMm2&&pair.First.MaxNativeIntegratedShearKn==pair.Second.MaxNativeIntegratedShearKn),
            "Reviewed baseline/explicit demand scopes are not comparable.");
        Need(Hash(q.IndependentEvidenceSha256)&&Sha(independentEvidence)==q.IndependentEvidenceSha256,"Exact independent continuum evidence needed.");
        double[] X=[pt.X1RelativeMm,pt.X2RelativeMm,pt.X3RelativeMm,pt.X4RelativeMm];
        double[] Y=[pt.Y1RelativeMm,pt.Y2RelativeMm,pt.Y3RelativeMm,pt.Y4RelativeMm];
        Need(X.Concat(Y).All(double.IsFinite)&&pt.NullSegment is >=1 and <=4&&double.IsFinite(pt.DepthMm)&&pt.DepthMm>0,"Wrong explicit perimeter inputs.");
        Need(X[0]<X[1]&&X[0]==X[3]&&X[1]==X[2]&&Y[0]<Y[2]&&Y[0]==Y[1]&&Y[2]==Y[3]&&pt.NullSegment==2,
            "Only the reviewed CCW rectangular U control with +X side inactive is supported.");
        using var doc=JsonDocument.Parse(explicitRaw);
        var tables=doc.RootElement.GetProperty("tables").EnumerateArray().ToDictionary(x=>Text(x,"k"),StringComparer.Ordinal);
        Dictionary<string,string>[] Rows(string key,int n){
            var t=tables[key];var f=t.GetProperty("f").EnumerateArray().Select(x=>x.GetString()!).ToArray();var d=t.GetProperty("d").EnumerateArray().Select(x=>x.GetString()??"").ToArray();
            Need(t.GetProperty("rc").GetInt32()==0&&t.GetProperty("n").GetInt32()==n&&f.Length>0&&n*f.Length==d.Length,"Missing exact native override rows.");
            return Enumerable.Range(0,n).Select(i=>f.Select((k,j)=>(k,d[i*f.Length+j])).ToDictionary(x=>x.k,x=>x.Item2)).ToArray();
        }
        var rows=Rows("Concrete Slab Design Overwrites - Punching Shear - Perimeter",4);
        for(int i=0;i<4;i++){
            var row=rows.Single(r=>r["PointNum"]==(i+1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            static double Num(string s)=>double.TryParse(s,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var d)?d:double.NaN;
            Need(row["UniqueName"]==pt.Point&&Near(Num(row["XCoord"]),X[i],1e-9)&&Near(Num(row["YCoord"]),Y[i],1e-9)&&Near(Num(row["Radius"]),0,1e-9)&&row["IsNull"]==(i+1==pt.NullSegment?"Yes":"No"),"Native perimeter readback differs from reviewed U control.");
        }
        var geo=Rows("Concrete Slab Design Overwrites - Punching Shear - General",q.Explicit.Columns.Length);
        var native=geo.Single(r=>r["UniqueName"]==pt.Point);
        Need(native["Perimeter"]=="Specified Perimeter"&&native["EffDepthType"]=="Specified"&&native["LocationType"]=="Auto"&&native["RebarType"]=="None"&&
            geo.Where(r=>r["UniqueName"]!=pt.Point).All(r=>r["Perimeter"]=="Auto"&&r["EffDepthType"]=="Auto"),"Unexpected native punching overwrite scope.");
        var pa=a.Punching.Single(p=>p.Point==pt.Point);var pb=b.Punching.Single(p=>p.Point==pt.Point);
        double length=0;
        for(int i=0;i<4;i++)if(i+1!=pt.NullSegment){int j=(i+1)%4;length+=Math.Sqrt(Math.Pow(X[i]-X[j],2)+Math.Pow(Y[i]-Y[j],2));}
        Need(pa.Xmm==pb.Xmm&&pa.Ymm==pb.Ymm&&pb.NativeLocation=="Edge"&&pb.NativeReinforcementType=="None"&&Near(pb.DepthMm,pt.DepthMm,0.001)&&Near(pb.PerimeterMm,length,0.25),"Reported explicit punching edge, geometry, or depth mismatch.");
        using var independent=JsonDocument.Parse(independentEvidence);
        var evidence=independent.RootElement;
        var direct=evidence.GetProperty("model_V_MX_MY").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
        var nativeRead=evidence.GetProperty("actual_V_MU2_MU3").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
        Need(Text(evidence,"model")=="continuous"&&Near(Fin(evidence,"C"),pb.Xmm/1000,1e-9)&&Near(Fin(evidence,"b0"),length/1000,1e-9)&&
            direct.Length==3&&nativeRead.Length==3&&direct.All(double.IsFinite)&&direct[0]>0&&Near(nativeRead[0],Math.Abs(pb.VuKn),1e-8)&&
            Near(nativeRead[1],pb.NativeMu2KnM,1e-8)&&Near(nativeRead[2],pb.NativeMu3KnM,1e-8),"Independent continuum record is not tied to the exact native C2 output.");
        double nativeVu=Math.Abs(pb.VuKn),autoVu=Math.Abs(pa.VuKn),difference=Math.Abs(nativeVu-direct[0]);
        double relative=difference/direct[0];
        const double limit=.02;
        return new("EXPLICIT_C2_NATIVE_VS_CONTINUUM_DIAGNOSTIC_ONLY",pt.Point,length,autoVu,nativeVu,nativeVu-autoVu,
            direct[0],difference,relative,limit,q.IndependentEvidenceSha256,direct[1],direct[2],pb.NativeMu2KnM,pb.NativeMu3KnM,
            relative>limit?"NOT_CHECKED_GEOMETRIC_VU_DISAGREEMENT":"NOT_CHECKED_SINGLE_MESH_AND_LOCAL_MOMENTS","NOT_CHECKED","NOT_CHECKED");
    }
}
