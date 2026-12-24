namespace FoundationDesigner.ETABS;

/// <summary>Pure strip grade proposal/readback. It never calls a native writer.</summary>
public static class NativeStripGrade {
     public sealed record NativeTable(int Version, string[] Fields, string[][] Rows);
    public sealed record StripGeometry(string Id, string Layer, string[] OrderedNodes, double[] X, double[] Y, double[] Z,
        double[] BackLeft, double[] BackRight, double[] AheadLeft, double[] AheadRight, bool[] AutoWiden);
    public sealed record Grade(string ActualName, double FyMpa, double FuMpa);
static readonly string[] Required=["StripName","StripLayer","DesignType","DoDesign","IgnorePT","RebarMat","CoverType","LLRF"];
 static readonly HashSet<string> Allowed=new(Required.Concat(["TopCov","BotCov"]),StringComparer.Ordinal);
 static void Must(bool x,string s){if(!x)throw new InvalidOperationException(s);}
 static Dictionary<string,string[]> Rows(NativeTable t){
   Must(t.Version==2&&t.Fields.Length>=Required.Length&&t.Fields.Distinct(StringComparer.Ordinal).Count()==t.Fields.Length&&Required.All(t.Fields.Contains)&&t.Fields.All(Allowed.Contains),"unexpected native import schema");
   int id=Array.IndexOf(t.Fields,"StripName"),layer=Array.IndexOf(t.Fields,"StripLayer");
   var map=new Dictionary<string,string[]>(StringComparer.Ordinal);
   foreach(var row in t.Rows){
      Must(row.Length==t.Fields.Length&&!string.IsNullOrWhiteSpace(row[id])&&row[layer] is "A" or "B"&&map.TryAdd(row[id],row),"bad or duplicate strip row");
   }
   Must(map.Count>0,"no actual strip rows");return map;
 }
 static Dictionary<string,StripGeometry> Geometry(IReadOnlyList<StripGeometry> g){
   var map=new Dictionary<string,StripGeometry>(StringComparer.Ordinal);
   foreach(var a in g){
    int n=a.OrderedNodes.Length;
    Must(a.Layer is "A" or "B"&&n>=2&&a.AutoWiden.Length==n&&a.OrderedNodes.All(x=>!string.IsNullOrWhiteSpace(x))&&
      new[]{a.X,a.Y,a.Z,a.BackLeft,a.BackRight,a.AheadLeft,a.AheadRight}.All(v=>v.Length==n&&v.All(double.IsFinite))&&a.BackLeft.Concat(a.BackRight).Concat(a.AheadLeft).Concat(a.AheadRight).All(x=>x>=0)&&map.TryAdd(a.Id,a),"missing/duplicate/invalid independent typed geometry");
   }
   return map;
 }
 public static NativeTable Plan(NativeTable t,IReadOnlyList<StripGeometry> original,IReadOnlyDictionary<string,string> roster,Grade selected,double desiredFyMpa){
   var rows=Rows(t);var g=Geometry(original);
   Must(!string.IsNullOrWhiteSpace(selected.ActualName)&&desiredFyMpa is 415 or 500&&double.IsFinite(selected.FyMpa)&&double.IsFinite(selected.FuMpa)&&Math.Abs(selected.FyMpa-desiredFyMpa)<1e-6&&selected.FuMpa>=selected.FyMpa,"selected real native material does not match reviewed grade");
   Must(rows.Keys.ToHashSet().SetEquals(roster.Keys)&&g.Keys.ToHashSet().SetEquals(roster.Keys),"partial or extraneous A/B roster");
   int lay=Array.IndexOf(t.Fields,"StripLayer"),mat=Array.IndexOf(t.Fields,"RebarMat");
   foreach(var (id,row) in rows)Must(row[lay]==roster[id]&&row[lay]==g[id].Layer,"native layer disagrees with exact roster, no assignment");
   return new(t.Version,[..t.Fields],t.Rows.Select(r=>r.Select((v,i)=>i==mat?selected.ActualName:v).ToArray()).ToArray());
 }
 public static void Verify(NativeTable before,NativeTable proposed,NativeTable after,IReadOnlyList<StripGeometry> original,IReadOnlyList<StripGeometry> fresh,Grade expected){
   var b=Rows(before);var p=Rows(proposed);var a=Rows(after);var u=Geometry(original);var v=Geometry(fresh);
   Must(before.Fields.SequenceEqual(proposed.Fields)&&before.Fields.SequenceEqual(after.Fields)&&a.Keys.ToHashSet().SetEquals(b.Keys)&&p.Keys.ToHashSet().SetEquals(b.Keys)&&u.Keys.ToHashSet().SetEquals(b.Keys)&&v.Keys.ToHashSet().SetEquals(b.Keys),"schema or roster changed");
   int grade=Array.IndexOf(after.Fields,"RebarMat"),lay=Array.IndexOf(after.Fields,"StripLayer");
   foreach(var (id,old) in b){
      var x=u[id];var y=v[id];
      Must(p[id][grade]==expected.ActualName&&p[id].Where((_,i)=>i!=grade).SequenceEqual(old.Where((_,i)=>i!=grade))&&a[id].SequenceEqual(p[id])&&p[id][lay]==x.Layer&&a[id][lay]==y.Layer,"A/B layer, grade or unrelated native design field changed");
      Must(x.OrderedNodes.SequenceEqual(y.OrderedNodes)&&x.X.SequenceEqual(y.X)&&x.Y.SequenceEqual(y.Y)&&x.Z.SequenceEqual(y.Z)&&x.BackLeft.SequenceEqual(y.BackLeft)&&x.BackRight.SequenceEqual(y.BackRight)&&x.AheadLeft.SequenceEqual(y.AheadLeft)&&x.AheadRight.SequenceEqual(y.AheadRight)&&x.AutoWiden.SequenceEqual(y.AutoWiden),"native strip geometry changed");
   }
 }
 public sealed record AuditRow(string Name,string Layer,string NativeMaterial);
 public sealed record AuditResult(string Status,bool AutomaticWriterVerified,string SelectedMaterial,AuditRow[] Rows,string Reason);
 public static AuditResult Audit(NativeTable actual,IReadOnlyList<StripGeometry> geometry,IReadOnlyDictionary<string,string> roster,Grade selected,double desiredFyMpa)
 {
   var proposed=Plan(actual,geometry,roster,selected,desiredFyMpa);
   int id=Array.IndexOf(proposed.Fields,"StripName"),layer=Array.IndexOf(proposed.Fields,"StripLayer"),mat=Array.IndexOf(proposed.Fields,"RebarMat");
   var observed=actual.Rows.Select(r=>new AuditRow(r[id],r[layer],r[mat])).OrderBy(r=>r.Name,StringComparer.Ordinal).ToArray();
   bool match=observed.All(r=>r.NativeMaterial==selected.ActualName);
   return new(match?"NATIVE_STRIP_GRADE_READBACK_MATCHED":"NOT_CHECKED_NATIVE_STRIP_GRADE_MISMATCH",false,selected.ActualName,observed,
      match?"Observed assignments only; no automatic writer was used or verified.":"Native material on one or more strips does not match selected grade. Do not start structural design.");
 }

}
