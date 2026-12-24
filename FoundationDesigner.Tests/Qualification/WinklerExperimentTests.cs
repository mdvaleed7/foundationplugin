using Xunit.Abstractions;

namespace FoundationDesigner.Tests.Qualification;

public sealed class WinklerExperimentTests(ITestOutputHelper output)
{
    const double L=6, B=4, Nu=.2, K=20000, W=.001;
    static readonly double D=25e6*Math.Pow(.2,3)/(12*(1-Nu*Nu));
    static readonly double A=Math.PI/L, C=Math.PI/B;
    static double Wave(double a) => a*a+C*C;
    static double ModeLoad(double a, double w, double k) => (D*Math.Pow(Wave(a),2)+k)*w;
    static double Q(double x,double y,double k) =>
        (ModeLoad(A,W,k)*Math.Sin(A*x)+ModeLoad(3*A,.015*W,k)*Math.Sin(3*A*x))*Math.Sin(C*y);

    [Theory]
    [InlineData(1)]
    [InlineData(K)]
    public void TwoModeManufacturedMomentsAndReactionsConverge(double k)
    {
        // Independently differentiate the continuous manufactured displacement; integrate sine modes analytically.
        var modes = new[] { (a:A, amplitude:W, centre:1d), (a:3*A, amplitude:.015*W, centre:-1d) };
        double mx=modes.Sum(m=>D*m.amplitude*m.centre*(m.a*m.a+Nu*C*C));
        double my=modes.Sum(m=>D*m.amplitude*m.centre*(Nu*m.a*m.a+C*C));
        double soil=modes.Sum(m=>k*m.amplitude*4/(m.a*C));
        double edge=modes.Sum(m=>D*Math.Pow(Wave(m.a),2)*m.amplitude*4/(m.a*C));
        var exact = new[] { .985*W, mx, my, soil, edge };
        double[]? prev=null;
        foreach (int n in new[] { 8, 16, 32, 64 })
        {
            var r=WinklerExperiment.Solve(n,L,B,D,Nu,k,(x,y)=>Q(x,y,k));
            var found=new[] { r.W,r.Mx,r.My,r.Soil,r.Edge };
            var errors=found.Zip(exact,(a,b)=>Math.Abs(a/b-1)).ToArray();
            if (prev is not null)
                for (int i=0;i<errors.Length;i++) if (k != 1 || i != 3) Assert.InRange(errors[i]/prev[i],.15,.40);
            prev=errors;
            Assert.InRange(Math.Abs(r.Soil+r.Edge-r.Load),0,1e-6);
            output.WriteLine($"k={k} n={n} w_m={r.W:G10} Mx_kNm/m={r.Mx:G10} My_kNm/m={r.My:G10} Rsoil_kN={r.Soil:G10} Redge_kN={r.Edge:G10} direct_res={r.Residual:G3} rel_errors={string.Join(",",errors.Select(e=>e.ToString("G4")))}");
        }
        Assert.All(prev!, e=>Assert.InRange(e,0,.002));
        output.WriteLine("Analytic: "+string.Join(", ",exact.Select(v=>v.ToString("G12"))));
    }

    [Fact]
    public void InvalidInputUpliftAndNonconvergenceReturnNoResult()
    {
        Assert.Throws<ArgumentOutOfRangeException>(()=>WinklerExperiment.Solve(16,L,B,D,Nu,0,(_,_)=>1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>WinklerExperiment.Solve(16,L,B,D,Nu,K,(_,_)=>double.NaN));
        Assert.Throws<InvalidOperationException>(()=>WinklerExperiment.Solve(16,L,B,D,Nu,K,(x,y)=>-Q(x,y,K)));
        Assert.Throws<InvalidOperationException>(()=>WinklerExperiment.Solve(16,L,B,D,Nu,K,(x,y)=>Q(x,y,K),1));
    }
}
