namespace FoundationDesigner.Core.Analysis;

/// <summary>Signed response extraction only. Does not select code sections, design strips, perimeters or capacity.</summary>
public static class RaftDemands
{
    public enum Axis { X, Y }
    public enum FreeSide { Negative, Positive }
    public sealed record StripMoment(double SignedKnM,double PositiveKnM,double NegativeKnM,double SignedTwistKnM,
        double QuadratureDeltaKnM,double AbsoluteTwistKnM);
    public sealed record VerticalFreeBody(double AppliedDownKn,double SoilUpKn,double NetDownKn,double QuadratureDeltaKn);
    public readonly record struct Rectangle(double XMinM,double XMaxM,double YMinM,double YMaxM);

    /// <summary>x-normal integrates Mx in Y, y-normal integrates My in X. Twist is separate, not a design combination.</summary>
    public static StripMoment IntegrateStripMoment(FreeEdgeRaft.Result solution,Axis normal,double sectionM,
        double tangentMinM,double tangentMaxM)
    {
        var (p,field)=Source(solution);
        CheckAxis(normal);
        double normalLimit=(normal==Axis.X?p.LengthM:p.WidthM)/2;
        double tangentLimit=(normal==Axis.X?p.WidthM:p.LengthM)/2;
        if(!double.IsFinite(sectionM)||Math.Abs(sectionM)>normalLimit||
            !double.IsFinite(tangentMinM)||!double.IsFinite(tangentMaxM)||tangentMinM< -tangentLimit||
            tangentMaxM>tangentLimit||tangentMinM>=tangentMaxM)
            throw new ArgumentException("Section and strip bounds must lie on the solved footprint.");
        var coarse=Sum(24); var fine=Sum(40);
        double delta=new[]{Math.Abs(fine.Pos-coarse.Pos),Math.Abs(fine.Neg-coarse.Neg),
            Math.Abs(fine.Twist-coarse.Twist),Math.Abs(fine.AbsTwist-coarse.AbsTwist)}.Max();
        double scale=Math.Max(1,Math.Max(fine.Pos,Math.Max(-fine.Neg,fine.AbsTwist)));
        if(!double.IsFinite(delta)||!double.IsFinite(scale)||delta>1e-4*scale)
            throw new InvalidOperationException("Strip quadrature did not resolve the signed demand.");
        return new(fine.Pos+fine.Neg,fine.Pos,fine.Neg,fine.Twist,delta,fine.AbsTwist);

        (double Pos,double Neg,double Twist,double AbsTwist) Sum(int order)
        {
            var (nodes,weights)=FreeEdgeRaft.Gauss(order);
            double positive=0,negative=0,twist=0,absTwist=0;
            for(int i=0;i<nodes.Length;i++)
            {
                double t=(tangentMinM+tangentMaxM+(tangentMaxM-tangentMinM)*nodes[i])/2;
                var s=normal==Axis.X?field(sectionM,t):field(t,sectionM);
                double w=weights[i]*(tangentMaxM-tangentMinM)/2;
                double m=normal==Axis.X?s.MxKnMPerM:s.MyKnMPerM;
                positive+=w*Math.Max(0,m); negative+=w*Math.Min(0,m); twist+=w*s.MxyKnMPerM; absTwist+=w*Math.Abs(s.MxyKnMPerM);
            }
            return(positive,negative,twist,absTwist);
        }
    }

    /// <summary>Force on one physical free-edge side of a full-width cut. Positive net down requires upward transfer across the cut.</summary>
    public static VerticalFreeBody IntegrateFullWidthCut(FreeEdgeRaft.Result solution,Axis normal,double sectionM,FreeSide side)
    {
        var (p,field)=Source(solution);
        CheckAxis(normal);
        if(!Enum.IsDefined(side)) throw new ArgumentException("Explicit cut side is required.");
        double x=p.LengthM/2,y=p.WidthM/2;
        double limit=normal==Axis.X?x:y;
        if(!double.IsFinite(sectionM)||Math.Abs(sectionM)>=limit)
            throw new ArgumentException("Cut must be strictly inside the footprint.");
        var rect=(normal,side) switch
        {
            (Axis.X,FreeSide.Negative)=>new Rectangle(-x,sectionM,-y,y),
            (Axis.X,FreeSide.Positive)=>new Rectangle(sectionM,x,-y,y),
            (Axis.Y,FreeSide.Negative)=>new Rectangle(-x,x,-y,sectionM),
            _=>new Rectangle(-x,x,sectionM,y)
        };
        return FreeBody(p,field,rect);
    }

    /// <summary>Net vertical demand inside an explicitly supplied, strictly interior rectangular control area. Not a code punching check.</summary>
    public static VerticalFreeBody IntegrateInteriorControlArea(FreeEdgeRaft.Result solution,Rectangle rect)
    {
        var (p,field)=Source(solution);
        double x=p.LengthM/2,y=p.WidthM/2;
        if(new[]{rect.XMinM,rect.XMaxM,rect.YMinM,rect.YMaxM}.Any(v=>!double.IsFinite(v))||
            rect.XMinM<= -x||rect.XMaxM>=x||rect.YMinM<= -y||rect.YMaxM>=y||
            rect.XMinM>=rect.XMaxM||rect.YMinM>=rect.YMaxM)
            throw new ArgumentException("Control rectangle must lie strictly inside raft; unsupported edge/corner/opening cases.");
        return FreeBody(p,field,rect);
    }

    private static VerticalFreeBody FreeBody(FreeEdgeRaft.Input p,Func<double,double,FreeEdgeRaft.Point> field,Rectangle r)
    {
        double applied=0,appliedMagnitude=0;
        foreach(var patch in p.Loads)
        {
            double x0=Math.Max(r.XMinM,patch.XMinM),x1=Math.Min(r.XMaxM,patch.XMaxM);
            double y0=Math.Max(r.YMinM,patch.YMinM),y1=Math.Min(r.YMaxM,patch.YMaxM);
            if(x0>=x1||y0>=y1) continue;
            // Affine patch load integrates exactly using the intersection rectangle centroid.
            double mean=patch.PressureKpa+patch.GradientXKpaPerM*(x0+x1-patch.XMinM-patch.XMaxM)/2
                +patch.GradientYKpaPerM*(y0+y1-patch.YMinM-patch.YMaxM)/2;
            double resultant=mean*(x1-x0)*(y1-y0);
            applied+=resultant;
            appliedMagnitude+=Math.Abs(resultant);
        }
        double coarse=Soil(16),fine=Soil(28),delta=Math.Abs(fine-coarse);
        if(!double.IsFinite(applied)||!double.IsFinite(appliedMagnitude)||!double.IsFinite(delta)||!double.IsFinite(fine)||
            fine<0||delta>1e-4*Math.Max(1,Math.Max(fine,appliedMagnitude)))
            throw new InvalidOperationException("Soil-pressure quadrature did not resolve the local vertical free body.");
        return new(applied,fine,applied-fine,delta);

        double Soil(int order)
        {
            var (nodes,weights)=FreeEdgeRaft.Gauss(order);
            double sum=0;
            var xs=Split(r.XMinM,r.XMaxM);var ys=Split(r.YMinM,r.YMaxM);
            for(int i=1;i<xs.Length;i++)
            for(int j=1;j<ys.Length;j++)
                FreeEdgeRaft.Integrate(nodes,weights,xs[i-1],xs[i],ys[j-1],ys[j],
                    (x,y,w)=>sum+=w*field(x,y).PressureKpa);
            return sum;
        }
        static double[] Split(double min,double max)=>min<0&&max>0?new[]{min,0,max}:new[]{min,max};
    }

    private static (FreeEdgeRaft.Input,Func<double,double,FreeEdgeRaft.Point>) Source(FreeEdgeRaft.Result result)
    {
        if(result.SourceInput is not { } p || result.EvaluateSolvedField is not { } f)
            throw new InvalidOperationException("Demand integration requires the in-memory result of the exact physical patch solve. JSON plot samples are insufficient.");
        return(p,f);
    }
    private static void CheckAxis(Axis normal)
    {
        if(!Enum.IsDefined(normal)) throw new ArgumentException("Explicit section normal X or Y is required.");
    }
}
