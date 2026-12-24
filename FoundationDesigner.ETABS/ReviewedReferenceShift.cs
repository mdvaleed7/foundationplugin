namespace FoundationDesigner.ETABS;
/// <summary>Pure signed six-component reference transformation in global Cartesian axes. This does not qualify lateral/torsional foundation resistance.</summary>
public static class ReviewedReferenceShift
{
    public record V(double X,double Y,double Z){
        public static V operator +(V a,V b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static V operator -(V a,V b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static V Cross(V a,V b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        public bool Finite=>double.IsFinite(X)&&double.IsFinite(Y)&&double.IsFinite(Z);
    }
    public record Result(V Source,V Target,V Force,V OriginalMoment,V TargetMoment,V OriginMoment);
    public static Result Move(V source,V target,V force,V moment)
    {
        if(new[]{source,target,force,moment}.Any(x=>x is null||!x.Finite))throw new ArgumentException("Finite global vectors required.");
        var transformed=moment+V.Cross(source-target,force);var origin=moment+V.Cross(source,force);var recovered=transformed+V.Cross(target,force);
        bool Near(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=1e-8*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
        if(!transformed.Finite||!origin.Finite||!Near(origin.X,recovered.X)||!Near(origin.Y,recovered.Y)||!Near(origin.Z,recovered.Z))throw new ArgumentException("Reference force/moment invariant failed.");
        return new(source,target,force,moment,transformed,origin);
    }
}
