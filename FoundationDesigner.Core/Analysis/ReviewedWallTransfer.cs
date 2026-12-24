namespace FoundationDesigner.Core.Analysis;

/// <summary>Explicit signed concurrent wall-load transfer preview, preserving resultant and eccentric moment. No native analysis.</summary>
public static class ReviewedWallTransfer
{
    public record V(double X,double Y,double Z){public static V operator +(V a,V b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);public static V operator -(V a,V b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);public static V operator *(V a,double s)=>new(a.X*s,a.Y*s,a.Z*s);public static V Cross(V a,V b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);}
    public record Source(string WallId,string Case,string Classification,string State,V FromM,V ToM,double FootprintWidthM,V ResultantReferenceM,V ForceKn,V MomentKnM,
        string GeometryEvidence,string ConcurrentLoadEvidence,bool UniformEquivalentReviewed,bool CommonGlobalAxesReviewed);
    public record Load(V PositionM,V ForceKn,V MomentKnM);
    public record Output(IReadOnlyList<Load> Loads,V TotalForceKn,V TotalMomentAtOriginKnM,bool VerticalOnlyEligible,string NativeStatus);
    static bool Fin(V a)=>a!=null&&double.IsFinite(a.X)&&double.IsFinite(a.Y)&&double.IsFinite(a.Z);
    static bool Close(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=1e-8*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
    static bool Close(V a,V b)=>Close(a.X,b.X)&&Close(a.Y,b.Y)&&Close(a.Z,b.Z);
    public static Output Create(Source s,double targetSpacingM)
    {
        if(s is null||string.IsNullOrWhiteSpace(s.WallId)||string.IsNullOrWhiteSpace(s.Case)||s.Classification is not ("ULS" or "SLS")||s.State!="ConcurrentStatic"||
            !Fin(s.FromM)||!Fin(s.ToM)||!Fin(s.ResultantReferenceM)||!Fin(s.ForceKn)||!Fin(s.MomentKnM)||s.FromM.Z!=s.ToM.Z||
            !double.IsFinite(s.FootprintWidthM)||s.FootprintWidthM<=0||!double.IsFinite(targetSpacingM)||targetSpacingM<=0||
            string.IsNullOrWhiteSpace(s.GeometryEvidence)||string.IsNullOrWhiteSpace(s.ConcurrentLoadEvidence)||!s.UniformEquivalentReviewed||!s.CommonGlobalAxesReviewed)
            throw new ArgumentException("Explicit reviewed straight planar wall and signed concurrent static six DOF required; no dynamic envelopes or guessed axes/distribution.");
        var delta=s.ToM-s.FromM;double len=Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y),nDouble=Math.Ceiling(len/targetSpacingM);
        if(!double.IsFinite(len)||len<=0||nDouble<1||nDouble>4096)throw new ArgumentException("Invalid wall length or subdivision count.");
        int n=(int)nDouble;var center=(s.FromM+s.ToM)*.5;
        // Moment at line centre = moment at source reference + (reference - centre)×F.
        var centerM=s.MomentKnM+V.Cross(s.ResultantReferenceM-center,s.ForceKn);
        var loads=Enumerable.Range(0,n).Select(i=>new Load(s.FromM+delta*((i+.5)/n),s.ForceKn*(1d/n),centerM*(1d/n))).ToArray();
        var f=loads.Aggregate(new V(0,0,0),(a,b)=>a+b.ForceKn);var m=loads.Aggregate(new V(0,0,0),(a,b)=>a+b.MomentKnM+V.Cross(b.PositionM,b.ForceKn));
        var expectedM=s.MomentKnM+V.Cross(s.ResultantReferenceM,s.ForceKn);
        if(!Close(f,s.ForceKn)||!Close(m,expectedM))throw new ArgumentException("Signed six DOF transfer does not match independent resultant at origin.");
        // No dropping lateral/torsional forces even if a vertical-only solver cannot support them.
        bool vertical=s.ForceKn.X==0&&s.ForceKn.Y==0&&centerM.Z==0;
        return new(loads,f,m,vertical,vertical?"NOT_CHECKED_NATIVE_WALL_LOAD":"NOT_CHECKED_LATERAL_OR_TORSIONAL_PATH");
    }
}
