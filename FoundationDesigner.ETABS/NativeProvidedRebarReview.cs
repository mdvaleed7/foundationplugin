namespace FoundationDesigner.ETABS;

/// <summary>Bounded exact SAFE22.7 provided-rebar definition verification; no design result or development approval.</summary>
public static class NativeProvidedRebarReview
{
    public const string GeometryTable="Slab Rebar Object Geometry",AssignmentsTable="Slab Rebar Property Assignments",PreferencesTable="Concrete Design Preferences - IS 456-2000",StripTable="Concrete Slab Design Overwrites - Strip Based";
    public record Bar(string Name,string Axis,string Face,double X1,double Y1,double X2,double Y2,double WidthLeftM,double WidthRightM,int Count,double SpacingM);
    public record Strip(string Name,string Layer);
    public record Request(string ModelPath,string ModelSha256,bool Locked,string UniformAreaId,double ThicknessM,double DatumZM,double TopCoverM,double BottomCoverM,
        string Material,string BarSizeName,string InnerLayer,IReadOnlyList<Bar> Bars,IReadOnlyList<Strip> Strips,string ReviewedScopeEvidence);
    public record Table(string Key,int Version,int Rows,string[] Fields,string?[] Cells,Dictionary<string,string> Units);
    public record Evidence(string ModelSha256,string Version,string Units,string Code,bool Locked,string UniformAreaId,double ThicknessM,double DatumZM,string Cardinal,bool ExplicitPointOffsetsAbsent,
        string Material,double FyMpa,double BarDiameterM,double BarAreaM2,IReadOnlyList<Table> Tables,double MinXM,double MaxXM,double MinYM,double MaxYM);
    public record VerifiedBar(string Name,string Axis,string Face,int Count,double SpacingM,double WidthM,double VertOffsetM,double ClearCoverM,double EffectiveDepthM,double NominalProvidedSteelMm2);
    public record Result(string Status,string Reason,IReadOnlyList<VerifiedBar> ProvidedBars,IReadOnlyList<Strip> StripAssignments,string RequiredReinforcement,string DevelopmentAndActualBarCenters,string NativeCrackWidth,string StructuralDesign);
    static bool Fin(double x)=>double.IsFinite(x);
    static bool Near(double a,double b,double tol=1e-8)=>Fin(a)&&Fin(b)&&Math.Abs(a-b)<=tol;
    static void Need([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition,string message){if(!condition)throw new ArgumentException(message);}
    public static Result Verify(Request q,Evidence e){
        Need(q is not null&&e is not null&&q.ModelSha256 is {Length:64}&&q.ModelSha256.All(Uri.IsHexDigit)&&q.ModelSha256.Equals(e.ModelSha256,StringComparison.OrdinalIgnoreCase)&&q.Locked==e.Locked&&
            e.Version=="22.7.0"&&e.Units=="kN_m_C"&&e.Code is "IS 456:2000" or "IS 456-2000"&&q.UniformAreaId==e.UniformAreaId&&Near(q.ThicknessM,e.ThicknessM)&&Near(q.DatumZM,e.DatumZM)&&e.Cardinal=="Middle"&&e.ExplicitPointOffsetsAbsent&&Fin(e.MinXM)&&Fin(e.MaxXM)&&Fin(e.MinYM)&&Fin(e.MaxYM)&&e.MaxXM>e.MinXM&&e.MaxYM>e.MinYM,
            "Exact saved SAFE22.7 source, one reviewed uniform middle-insertion area and zero explicit point offsets required.");
        Need(!string.IsNullOrWhiteSpace(q.ReviewedScopeEvidence)&&q.ThicknessM>=.3&&q.TopCoverM>=.05&&q.BottomCoverM>=.05&&Fin(q.TopCoverM)&&Fin(q.BottomCoverM)&&q.Material==e.Material&&!string.IsNullOrWhiteSpace(q.Material)&&
            Near(e.FyMpa,415)&&q.BarSizeName=="16"&&Near(e.BarDiameterM,.016)&&Fin(e.BarAreaM2)&&Math.Abs(e.BarAreaM2-Math.PI*.016*.016/4)<=.01*Math.PI*.016*.016/4&&q.InnerLayer=="Layer B",
            "Only verified nominal Fe415, actual T16 catalog diameter, A outer/B inner and reviewed cover are in native readback scope.");
        Need(q.Bars is {Count:4}&&q.Strips is {Count:2}&&q.Bars.All(x=>x is not null&&!string.IsNullOrWhiteSpace(x.Name))&&q.Strips.All(x=>x is not null&&!string.IsNullOrWhiteSpace(x.Name))&&
            q.Bars.Select(x=>x.Name).Distinct().Count()==4&&q.Bars.Select(x=>(x.Axis,x.Face)).Distinct().Count()==4&&q.Bars.All(x=>x.Axis is "X" or "Y"&&x.Face is "Top" or "Bottom")&&q.Strips.Select(x=>x.Name).Distinct().Count()==2&&q.Strips.Select(x=>x.Layer).ToHashSet().SetEquals(new[]{"A","B"}),"Exact two-axis/four-face bar objects and two design strips required; no automatic whole-raft assumption.");
        Need(e.Tables is {Count:4}&&e.Tables.Select(x=>x.Key).Distinct().Count()==4,"Missing/duplicate native tables.");
        var geo=Rows(e,GeometryTable,2,4,new Dictionary<string,string>{{"Name",""},{"X1","m"},{"Y1","m"},{"X2","m"},{"Y2","m"},{"VertOffset","m"},{"WidthLeft","m"},{"WidthRight","m"},{"Layer",""}});
        var assigned=Rows(e,AssignmentsTable,1,4,new Dictionary<string,string>{{"Name",""},{"RebarSize",""},{"Material",""},{"BarNumType",""},{"TotalBars",""},{"MaxSpacing","m"}});
        var pref=Rows(e,PreferencesTable,4,1,new Dictionary<string,string>{{"CoverTop","m"},{"CoverBot","m"},{"BarSize",""},{"InnerLayer",""}}).Single();
        var strips=Rows(e,StripTable,2,2,new Dictionary<string,string>{{"StripName",""},{"StripLayer",""},{"DoDesign",""},{"RebarMat",""},{"CoverType",""},{"DesignType",""},{"LLRF",""}});
        Need(pref["BarSize"]==q.BarSizeName&&pref["InnerLayer"]==q.InnerLayer&&Near(N(pref,"CoverTop"),q.TopCoverM)&&Near(N(pref,"CoverBot"),q.BottomCoverM),"Native design preference bar size/cover/layer mismatch; not just placed bars.");
        Need(geo.Select(x=>x["Name"]).ToHashSet().SetEquals(q.Bars.Select(x=>x.Name))&&assigned.Select(x=>x["Name"]).ToHashSet().SetEquals(q.Bars.Select(x=>x.Name))&&strips.Select(x=>x["StripName"]).ToHashSet().SetEquals(q.Strips.Select(x=>x.Name)),"Exact provided rebar and design strip rosters do not match.");
        foreach(var s in q.Strips){var a=strips.Single(x=>x["StripName"]==s.Name);Need(a["StripLayer"]==s.Layer&&a["RebarMat"]==q.Material&&a["CoverType"]=="From Preferences"&&a["DoDesign"]=="Yes"&&a["DesignType"]=="Column Strip"&&Near(N(a,"LLRF"),1),"Native strip steel/cover/design type mismatch.");}
        var verified=new List<VerifiedBar>();foreach(var b in q.Bars){
            var g=geo.Single(r=>r["Name"]==b.Name);var a=assigned.Single(r=>r["Name"]==b.Name);string layer=b.Axis=="X"?"A":"B";
            Need(g["Layer"]==layer&&new[]{b.X1,b.X2,b.Y1,b.Y2,b.WidthLeftM,b.WidthRightM,b.SpacingM}.All(Fin)&&b.WidthLeftM>0&&b.WidthRightM>0&&b.Count>1&&b.SpacingM>0&&
                (b.Axis=="X"?Near(b.Y1,b.Y2)&&b.X2>b.X1:Near(b.X1,b.X2)&&b.Y2>b.Y1)&&Near(N(g,"X1"),b.X1)&&Near(N(g,"Y1"),b.Y1)&&Near(N(g,"X2"),b.X2)&&Near(N(g,"Y2"),b.Y2)&&Near(N(g,"WidthLeft"),b.WidthLeftM)&&Near(N(g,"WidthRight"),b.WidthRightM),"Provided native bar band geometry mismatch.");
            Need(b.Axis=="X"?b.X1>=e.MinXM&&b.X2<=e.MaxXM&&b.Y1-b.WidthRightM>=e.MinYM&&b.Y1+b.WidthLeftM<=e.MaxYM:b.Y1>=e.MinYM&&b.Y2<=e.MaxYM&&b.X1-b.WidthLeftM>=e.MinXM&&b.X1+b.WidthRightM<=e.MaxXM,"Provided bar band crosses physical uniform slab boundary.");
            Need(a["RebarSize"]==q.BarSizeName&&a["Material"]==q.Material&&a["BarNumType"]=="Total Bars"&&Near(N(a,"TotalBars"),b.Count)&&Near(N(a,"MaxSpacing"),b.SpacingM)&&Near((b.WidthLeftM+b.WidthRightM)/b.Count,b.SpacingM),"Actual provided bar size/material/count/spacing mismatch.");
            // SAFE Slab Rebar offset is bar center relative to model datum. For uniform middle insertion, faces at +/- h/2.
            double offset=N(g,"VertOffset"),cover=b.Face=="Top"?q.TopCoverM:q.BottomCoverM;double inner=b.Axis=="Y"?e.BarDiameterM:0;double expected=(q.ThicknessM/2-cover-inner-e.BarDiameterM/2)*(b.Face=="Top"?1:-1);
            Need(Near(offset,expected)&&Math.Sign(offset)==(b.Face=="Top"?1:-1),"Actual bar centroid vertical offset/face mismatch.");double actualCover=q.ThicknessM/2-Math.Abs(offset)-e.BarDiameterM/2;Need(Near(actualCover,cover+inner)&&actualCover>=.05,"Native clear cover/inner layer mismatch.");
            verified.Add(new(b.Name,b.Axis,b.Face,b.Count,b.SpacingM,b.WidthLeftM+b.WidthRightM,offset,actualCover,q.ThicknessM-actualCover-e.BarDiameterM/2,b.Count*e.BarAreaM2*1e6));
        }
        Need(verified.Where(x=>x.Face=="Bottom").All(b=>b.EffectiveDepthM>.05)&&verified.Where(x=>x.Face=="Top").All(b=>b.EffectiveDepthM>.05),"Effective depth invalid.");
        return new("PROVIDED_NATIVE_REBAR_DEFINITION_VERIFIED","Exact reviewed four objects + two strip assignments only. No required-steel comparison or code strength approval.",verified,q.Strips,"NOT_CHECKED_REQUIRED_STEEL","NOT_CHECKED_DEVELOPMENT_OR_INDIVIDUAL_BAR_CENTRES","NOT_CHECKED_NATIVE_IS456_CRACK_WIDTH","NOT_CHECKED");
    }
    static IReadOnlyList<Dictionary<string,string?>> Rows(Evidence e,string key,int v,int n,Dictionary<string,string> required){var t=e.Tables.Single(x=>x.Key==key);Need(t.Version==v&&t.Rows==n&&t.Fields is not null&&t.Cells is not null&&t.Units is not null&&t.Fields.Distinct().Count()==t.Fields.Length&&(long)t.Cells.Length==(long)n*t.Fields.Length&&required.All(k=>t.Fields.Contains(k.Key)&&t.Units.TryGetValue(k.Key,out var u)&&u==k.Value),"Native schema/version/units/row count mismatch "+key);return Enumerable.Range(0,n).Select(i=>t.Fields.Select((f,j)=>(f,val:t.Cells[i*t.Fields.Length+j])).ToDictionary(x=>x.f,x=>x.val)).ToArray();}
    static double N(Dictionary<string,string?> r,string k){Need(double.TryParse(r[k],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double n)&&Fin(n),"Invalid native numeric field "+k);return n;}
}
