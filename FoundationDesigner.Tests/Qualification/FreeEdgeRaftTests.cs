using FoundationDesigner.Core.Analysis;
using Xunit.Abstractions;
using static FoundationDesigner.Core.Analysis.FreeEdgeRaft;

namespace FoundationDesigner.Tests.Qualification;

public sealed class FreeEdgeRaftTests(ITestOutputHelper output)
{
    static readonly Input Baseline = new(6,4,.2,25e6,.2,20000,new[]{new Patch(-3,3,-2,2,40)});
    [Fact]
    public void UniformPatchHasNoEdgesOrBendingReactions()
    {
        var r=Solve(Baseline);
        Assert.InRange(Math.Abs(r.SoilKn-960),0,1e-8);
        Assert.All(r.Samples,s=>
        {
            Assert.InRange(Math.Abs(s.DownM-.002),0,1e-12);
            Assert.InRange(Math.Abs(s.PressureKpa-40),0,1e-7);
            Assert.InRange(Math.Abs(s.MxKnMPerM)+Math.Abs(s.MyKnMPerM)+Math.Abs(s.MxyKnMPerM),0,1e-8);
        });
    }

    [Fact]
    public void AffineExactFreeEdgeModeHasCorrectSignedFirstMomentsAndNoBending()
    {
        var p=Baseline;
        var r=SolveCore(p,(g,w,f)=>Integrate(g,w,-3,3,-2,2,(x,y,a)=>f(x,y,a*(40+2*x-3*y))));
        Assert.All(r.Samples,s=> {
            Assert.InRange(Math.Abs(s.PressureKpa-(40+2*s.X-3*s.Y)),0,1e-7);
            Assert.InRange(Math.Abs(s.MxKnMPerM)+Math.Abs(s.MyKnMPerM)+Math.Abs(s.MxyKnMPerM),0,1e-8);
        });
        Assert.InRange(Math.Abs(r.Samples.Average(s=>s.PressureKpa*s.X)-7),0,1e-8);
        Assert.InRange(Math.Abs(r.Samples.Average(s=>s.PressureKpa*s.Y)+14.0/3),0,1e-8);
    }

    [Fact]
    public void ManufacturedFreeEdgePolynomialMatchesIndependentDisplacementAndSignedMomentField()
    {
        // w=0.002+0.0002*F(x/3)*F(y/2); F=(1-t^2)^4.
        // F and its first three derivatives vanish on the boundary: zero free-edge moments/twisting/shear.
        var p=Baseline;
        double d=25e6*.008/(12*(1-.04));
        double F(double t)=>Math.Pow(1-t*t,4);
        double Fp(double t)=>-8*t*Math.Pow(1-t*t,3);
        double Fpp(double t)=>-8+72*t*t-120*Math.Pow(t,4)+56*Math.Pow(t,6);
        double F4(double t)=>144-1440*t*t+1680*Math.Pow(t,4);
        var r=SolveCore(p,(g,w,f)=>Integrate(g,w,-3,3,-2,2,(x,y,a)=>
        {
            double x1=x/3,y1=y/2;
            double biharmonic=.0002*(F4(x1)*F(y1)/81+2*Fpp(x1)*Fpp(y1)/36+F(x1)*F4(y1)/16);
            f(x,y,a*(d*biharmonic+20000*(.002+.0002*F(x1)*F(y1))));
        }));
        foreach(var s in r.Samples)
        {
            double x=s.X/3,y=s.Y/2;
            double xx=.0002*Fpp(x)*F(y)/9, yy=.0002*F(x)*Fpp(y)/4;
            Assert.InRange(Math.Abs(s.DownM-(.002+.0002*F(x)*F(y))),0,1e-10);
            Assert.InRange(Math.Abs(s.MxKnMPerM-(-d*(xx+.2*yy))),0,1e-6);
            Assert.InRange(Math.Abs(s.MyKnMPerM-(-d*(yy+.2*xx))),0,1e-6);
            Assert.InRange(Math.Abs(s.MxyKnMPerM-(-d*.8*.0002*Fp(x)*Fp(y)/6)),0,1e-6);
        }
        var c=r.Samples[r.Samples.Count/2];
        output.WriteLine($"Manufactured free-edge w_mm={1000*c.DownM:G10}, Mx={c.MxKnMPerM:G10}, My={c.MyKnMPerM:G10}, soil_kN={r.SoilKn:G10}, order_diff={r.OrderRelativeDifference:G6}, guaranteed_min={r.MinGuaranteedPressureKpa:G8}");
    }

    [Fact]
    public void BroadEccentricPatchPublicEntryPointConservesNetLoadAndFreeEdgeFirstMoments()
    {
        var r=Solve(Baseline with { Loads=new[]{new Patch(-3,3,-2,2,40),new Patch(0,3,-2,2,10)} });
        Assert.InRange(Math.Abs(r.AppliedKn-1080),0,1e-8);
        Assert.InRange(Math.Abs(r.SoilKn-1080),0,1e-8);
        Assert.InRange(Math.Abs(r.XFirstMomentResidualKnM)+Math.Abs(r.YFirstMomentResidualKnM),0,1e-7);
        Assert.True(r.MinGuaranteedPressureKpa>0);
        Assert.True(r.Samples.Where(x=>x.X==3).Average(x=>x.DownM)>r.Samples.Where(x=>x.X==-3).Average(x=>x.DownM));
        output.WriteLine($"Public eccentric patch: F={r.SoilKn:G10}; delta={r.OrderRelativeDifference:G6}; lower pressure={r.MinGuaranteedPressureKpa:G8}");
    }
    [Fact]
    public void CompressionOnlyMatchedToIndependentHalfContactAffineBenchmark()
    {
        // w=x/3000 downward, q=k*max(w,0). Curvature zero and free boundaries exact.
        var r=SolveCompressionOnlyCandidate(Baseline with {
            Loads = new[]{new Patch(0,3,-2,2,10,20.0/3)}
        });
        Assert.InRange(Math.Abs(r.SoilCentreXM-2),0,1e-8);
        Assert.InRange(Math.Abs(r.SoilCentreYM),0,1e-8);
        var exactSemiContactArea=RaftDemands.IntegrateInteriorControlArea(r,new(-1,1,-.5,.5));
        Assert.InRange(Math.Abs(exactSemiContactArea.AppliedDownKn-10.0/3),0,1e-8);
        Assert.InRange(Math.Abs(exactSemiContactArea.SoilUpKn-10.0/3),0,1e-7);
        Assert.InRange(Math.Abs(exactSemiContactArea.NetDownKn),0,1e-7);
        var persisted=System.Text.Json.JsonSerializer.Deserialize<Result>(System.Text.Json.JsonSerializer.Serialize(r))!;
        Assert.Throws<InvalidOperationException>(()=>RaftDemands.IntegrateInteriorControlArea(persisted,new(-1,1,-.5,.5)));
        Assert.True(r.CompressionOnly);
        Assert.InRange(Math.Abs(r.SoilKn-120),0,1e-6);
        Assert.InRange(Math.Abs(r.ContactAreaM2-12),0,1e-8);
        Assert.InRange(Math.Abs(r.XFirstMomentResidualKnM),0,1e-6);
        Assert.All(r.Samples,s=>
        {
            Assert.InRange(Math.Abs(s.DownM-s.X/3000),0,1e-9);
            Assert.InRange(Math.Abs(s.PressureKpa-Math.Max(0,20000*s.X/3000)),0,1e-5);
            Assert.InRange(Math.Abs(s.MxKnMPerM)+Math.Abs(s.MyKnMPerM)+Math.Abs(s.MxyKnMPerM),0,1e-6);
        });
        output.WriteLine($"Semi-contact analytic: F={r.SoilKn:G10}, area={r.ContactAreaM2:G10}, deltaQ={r.ContactQuadratureRelativeDifference:G6}, deltaP={r.OrderRelativeDifference:G6}");
    }

    [Fact]
    public void CompressionOnlyFlexibleManufacturedFieldHasSignedBendingAndContactReactions()
    {
        // w=x/3000 + 0.0001*G(x/3)*F(y/2), G(t)=tF(t), F(t)=(1-t^2)^4.
        // Affine base plus smooth perturbation with zero moment/shear on all outer edges.
        // Both terms share the sign of x: exact active region is x>0.
        const double Amp=.0001;
        double d=25e6*.008/(12*(1-.04));
        double F(double t)=>Math.Pow(1-t*t,4);
        double F1(double t)=>-8*t*Math.Pow(1-t*t,3);
        double F2(double t)=>-8+72*t*t-120*Math.Pow(t,4)+56*Math.Pow(t,6);
        double F3(double t)=>144*t-480*Math.Pow(t,3)+336*Math.Pow(t,5);
        double F4(double t)=>144-1440*t*t+1680*Math.Pow(t,4);
        double G2(double t)=>2*F1(t)+t*F2(t);
        double G4(double t)=>4*F3(t)+t*F4(t);
        double W(double x,double y)=>x/3000+Amp*(x/3)*F(x/3)*F(y/2);
        var r=SolveCore(Baseline,(g,w,f)=>
        {
            double Q(double x,double y)
            {
                double u=x/3,v=y/2;
                double biharmonic=Amp*(G4(u)*F(v)/81+2*G2(u)*F2(v)/36+u*F(u)*F4(v)/16);
                return d*biharmonic+20000*Math.Max(0,W(x,y));
            }
            Integrate(g,w,-3,0,-2,2,(x,y,a)=>f(x,y,a*Q(x,y)));
            Integrate(g,w,0,3,-2,2,(x,y,a)=>f(x,y,a*Q(x,y)));
        },compressionOnly:true);
        // Integral of t*(1-t^2)^4 on [0,1]=1/10; integral of (1-t^2)^4 on [-1,1]=256/315.
        double exactF=120+20000*Amp*3*.1*2*(256.0/315);
        Assert.InRange(Math.Abs(r.SoilKn-exactF),0,1e-6);
        Assert.InRange(Math.Abs(r.ContactAreaM2-12),0,1e-8);
        foreach(var s in r.Samples)
        {
            double x=s.X/3,y=s.Y/2;
            double xx=Amp*G2(x)*F(y)/9, yy=Amp*x*F(x)*F2(y)/4;
            double xy=Amp*(F(x)+x*F1(x))*F1(y)/6;
            Assert.InRange(Math.Abs(s.DownM-W(s.X,s.Y)),0,1e-9);
            Assert.InRange(Math.Abs(s.PressureKpa-20000*Math.Max(0,W(s.X,s.Y))),0,1e-5);
            Assert.InRange(Math.Abs(s.MxKnMPerM-(-d*(xx+.2*yy))),0,1e-6);
            Assert.InRange(Math.Abs(s.MyKnMPerM-(-d*(yy+.2*xx))),0,1e-6);
            Assert.InRange(Math.Abs(s.MxyKnMPerM-(-d*.8*xy)),0,1e-6);
        }
        output.WriteLine($"Flexible semi-contact analytic: F={r.SoilKn:G10}/{exactF:G10} kN, area={r.ContactAreaM2:G10}, deltaQ={r.ContactQuadratureRelativeDifference:G6}, deltaP={r.OrderRelativeDifference:G6}, |Mx|max={r.Samples.Max(x=>Math.Abs(x.MxKnMPerM)):G8}");
    }

    [Fact]
    public void CompressionOnlyRejectsNetOverturningOutsideFootprint()
    {
        // Total compressive resultant is positive, but its x-coordinate lies outside the base.
        Assert.Throws<InvalidOperationException>(()=>SolveCore(Baseline,(g,w,f)=>
            Integrate(g,w,-3,3,-2,2,(x,y,a)=>f(x,y,a*(1+100*x))), compressionOnly:true));
    }

    [Fact]
    public void RejectsMissingSpringOutOfFootprintAndUnprovenContact()
    {
        Assert.Throws<ArgumentException>(()=>Solve(Baseline with { VerticalSpringKnPerM3=0 }));
        Assert.Throws<ArgumentException>(()=>Solve(Baseline with { Loads=new[]{new Patch(-4,0,-2,2,40)} }));
        Assert.Throws<InvalidOperationException>(()=>SolveCore(Baseline,(g,w,f)=>Integrate(g,w,-3,3,-2,2,(x,y,a)=>f(x,y,a*(10+20*x)))));
    }
}
