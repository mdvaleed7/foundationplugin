namespace FoundationDesigner.Core.Analysis;

/// <summary>Bounded linear full-contact free-edge Kirchhoff plate. SI: m, kN, kPa. No code checks.</summary>
public static class FreeEdgeRaft
{
    public sealed record Patch(double XMinM, double XMaxM, double YMinM, double YMaxM, double PressureKpa,
        double GradientXKpaPerM=0, double GradientYKpaPerM=0);
    public sealed record Input(double LengthM, double WidthM, double ThicknessM, double ElasticModulusKpa,
        double Poisson, double VerticalSpringKnPerM3, IReadOnlyList<Patch> Loads);
    public readonly record struct Point(double X, double Y, double DownM, double PressureKpa, double MxKnMPerM, double MyKnMPerM, double MxyKnMPerM);
    public sealed record Result(IReadOnlyList<Point> Samples, double AppliedKn, double SoilKn,
        double VerticalResidualKn, double YFirstMomentResidualKnM, double XFirstMomentResidualKnM,
        double MinGuaranteedPressureKpa, double OrderRelativeDifference, int PolynomialDegree,
        double ContactAreaM2, double ContactQuadratureRelativeDifference, bool CompressionOnly,
        double SoilCentreXM, double SoilCentreYM, double PolynomialUpperDownM, double PolynomialUpperPressureKpa)
    {
        internal Input? SourceInput { get; init; }
        internal Func<double,double,Point>? EvaluateSolvedField { get; init; }
    }

    /// <summary>Result only when global order refinement, force/first moments and strict positive contact pass.</summary>
    public static Result Solve(Input input) => SolvePatches(input, compressionOnly:false);

    /// <summary>Bounded unilateral analysis candidate; not qualified for project design.</summary>
    public static Result SolveCompressionOnlyCandidate(Input input) => SolvePatches(input, compressionOnly:true);
    private static Result SolvePatches(Input input, bool compressionOnly)
    {
        Validate(input);
        var p = input with { Loads=Array.AsReadOnly(input.Loads.ToArray()) };
        var loads = p.Loads;
        return SolveCore(p, (gx, gy, integrand) =>
        {
            foreach (var l in loads)
                Integrate(gx, gy, l.XMinM, l.XMaxM, l.YMinM, l.YMaxM,
                    (x,y,w) => integrand(x,y,w*(l.PressureKpa+l.GradientXKpaPerM*(x-(l.XMinM+l.XMaxM)/2)
                        +l.GradientYKpaPerM*(y-(l.YMinM+l.YMaxM)/2))));
        }, compressionOnly) with { SourceInput=p };
    }

    internal delegate void LoadIntegrator(double[] nodes, double[] weights, Action<double,double,double> load);
    internal static Result SolveCore(Input p, LoadIntegrator integrate, bool compressionOnly = false)
    {
        Validate(p);
        double d = p.ElasticModulusKpa*Math.Pow(p.ThicknessM,3)/(12*(1-p.Poisson*p.Poisson));
        if (!Positive(d)) throw new ArgumentOutOfRangeException(nameof(p));
        var (gx,gw)=Gauss(28);
        var coarse=AtDegree(10); var mid=AtDegree(14); var fine=AtDegree(18);

        double CheckDifference(Result a,Result b)
        {
            var wScale=a.Samples.Max(n=>Math.Abs(n.DownM));
            double mScale=a.Samples.Max(n=>Math.Max(Math.Abs(n.MxyKnMPerM),Math.Max(Math.Abs(n.MxKnMPerM),Math.Abs(n.MyKnMPerM))));
            double cap = Math.Max(mScale,a.AppliedKn*1e-6);
            double areaDelta= Math.Abs(a.ContactAreaM2-b.ContactAreaM2)/(p.LengthM*p.WidthM);
            return Math.Max(areaDelta, a.Samples.Zip(b.Samples,(u,v)=>Math.Max(Math.Abs(u.DownM-v.DownM)/wScale,
                Math.Max(Math.Abs(u.MxyKnMPerM-v.MxyKnMPerM), Math.Max(Math.Abs(u.MxKnMPerM-v.MxKnMPerM),Math.Abs(u.MyKnMPerM-v.MyKnMPerM)))/cap)).Max());
        }
        var diff=CheckDifference(fine,mid); var prior=CheckDifference(mid,coarse);
        for(int next=22; !Refined(diff,prior) && next<=26; next+=4)
        {
            prior=diff; mid=fine; fine=AtDegree(next); diff=CheckDifference(fine,mid);
        }
        if (!Refined(diff,prior))
            throw new InvalidOperationException($"Order refinement for deflection and moments did not pass ({diff:P4} vs prior {prior:P4}); no result.");
        if (!compressionOnly && !Positive(fine.MinGuaranteedPressureKpa))
            throw new InvalidOperationException("Continuous positive contact not certified; no linear result.");
        return fine with { OrderRelativeDifference=diff };

        static bool Refined(double d, double prev) => double.IsFinite(d) && d <= .02 && (d <= .001 || d <= prev);

        Result AtDegree(int degree)
        {
            int m=degree+1, n=m*m;
            var matrix=new double[n,n]; var f=new double[n];
            var b=new double[n]; var bx=new double[n]; var by=new double[n]; var bxy=new double[n];
            double x0=-p.LengthM/2, x1=-x0, y0=-p.WidthM/2,y1=-y0;
            double nu=p.Poisson, k=p.VerticalSpringKnPerM3;
            double applied=0, ax=0, ay=0;
            Integrate(gx,gw,x0,x1,y0,y1,(x,y,w)=>
            {
                Basis(x,y);
                for(int i=0;i<n;i++)
                for(int j=0;j<=i;j++)
                    matrix[i,j]+=w*(d*(bx[i]*bx[j]+by[i]*by[j]+nu*(bx[i]*by[j]+by[i]*bx[j])
                        +2*(1-nu)*bxy[i]*bxy[j])+k*b[i]*b[j]);
            });
            integrate(gx,gw,(x,y,qw)=>
            {
                Basis(x,y);
                for(int i=0;i<n;i++) f[i]+=qw*b[i];
                applied+=qw; ax+=qw*x; ay+=qw*y;
            });
            if(!Positive(applied)) throw new InvalidOperationException("Positive net applied load required.");
            var original=(double[,])matrix.Clone();
            var c=Cholesky(matrix,f);
            double contactAudit=0;
            double contactArea=p.LengthM*p.WidthM;
            if (compressionOnly)
            {
                if (Math.Abs(ax/applied)>=x1 || Math.Abs(ay/applied)>=y1)
                    throw new InvalidOperationException("No compressive equilibrium: load resultant outside footprint.");
                var (gn,wn)=Gauss(14);
                var (ga,wa)=Gauss(17);
                var contacts=new List<(double[] B,double Weight)>();
                FourPanels(gn,wn,(x,y,w)=>{Basis(x,y);contacts.Add(((double[])b.Clone(),w));});
                bool settled=false;
                for(int step=0;step<25;step++)
                {
                    var tangent=ActiveStiffness(c);
                    if (RelativeResidual(tangent,c)<1e-9)
                    {
                        settled=true;
                        break;
                    }
                    var next=Cholesky(tangent,f);
                    double currentEnergy=Energy(c);
                    bool decrease=false;
                    for(double fraction=1;fraction>=1.0/4096;fraction/=2)
                    {
                        var trial=c.Zip(next,(u,v)=>u+fraction*(v-u)).ToArray();
                        if(Energy(trial)<=currentEnergy+1e-12*Math.Max(1,Math.Abs(currentEnergy)))
                        {
                            c=trial;
                            decrease=true;
                            break;
                        }
                    }
                    if(!decrease) throw new InvalidOperationException("Compression-only line search failed; no result.");
                }
                if(!settled) throw new InvalidOperationException("Compression-only active set did not converge.");

                var main=Observe(gn,wn); var audit=Observe(ga,wa);
                contactArea=main.Area;
                contactAudit=new[]{Math.Abs(audit.F-main.F)/applied,
                    Math.Abs(audit.X-main.X)/(applied*p.LengthM),Math.Abs(audit.Y-main.Y)/(applied*p.WidthM),
                    Math.Abs(audit.Area-main.Area)/(p.LengthM*p.WidthM)}.Max();
                if(!double.IsFinite(contactAudit)||contactAudit>.01||!(contactArea>0))
                    throw new InvalidOperationException("Compression-only integration refinement failed; no result.");

                (double F,double X,double Y,double Area) Observe(double[] nodes,double[] weights)
                {
                    double f=0,xm=0,ym=0,area=0;
                    FourPanels(nodes,weights,(x,y,w)=>
                    {
                        Basis(x,y);
                        double wDown=Dot(c,b);
                        if(wDown<=0) return;
                        double r=k*wDown*w;
                        f+=r; xm+=r*x; ym+=r*y; area+=w;
                    });
                    return(f,xm,ym,area);
                }

                double[,] ActiveStiffness(double[] coeff)
                {
                    var a=(double[,])original.Clone();
                    foreach(var (basis,weight) in contacts)
                    {
                        if(Dot(coeff,basis)>0) continue;
                        for(int i=0;i<n;i++)
                        for(int j=0;j<=i;j++)
                            a[i,j]-=k*weight*basis[i]*basis[j];
                    }
                    return a;
                }

                double Energy(double[] coeff)
                {
                    double inactiveEnergy=0;
                    foreach(var (basis,weight) in contacts)
                    {
                        double value=Dot(coeff,basis);
                        if(value<0) inactiveEnergy+=k*weight*value*value;
                    }
                    return .5*(Dot(coeff,Multiply(original,coeff))-inactiveEnergy)-Dot(coeff,f);
                }
            }
            else if (RelativeResidual(original,c)>=1e-9)
                throw new InvalidOperationException("Direct discrete stiffness residual did not pass.");

            double RelativeResidual(double[,] stiffness,double[] coeff)
            {
                var r=Multiply(stiffness,coeff);
                double rr=0, loads=0;
                for(int i=0;i<n;i++) {rr+=(r[i]-f[i])*(r[i]-f[i]);loads+=f[i]*f[i];}
                var value=Math.Sqrt(rr/loads);
                return double.IsFinite(value)?value:double.PositiveInfinity;
            }
            double[] Multiply(double[,] stiffness,double[] coeff)
            {
                var values=new double[n];
                for(int i=0;i<n;i++)
                for(int j=0;j<=i;j++)
                {
                    double a=stiffness[i,j];
                    values[i]+=a*coeff[j];
                    if(i!=j) values[j]+=a*coeff[i];
                }
                return values;
            }

            void FourPanels(double[] nodes,double[] weights,Action<double,double,double> action)
            {
                Integrate(nodes,weights,x0,0,y0,0,action); Integrate(nodes,weights,0,x1,y0,0,action);
                Integrate(nodes,weights,x0,0,0,y1,action); Integrate(nodes,weights,0,x1,0,y1,action);
            }
            double magnitude=c.Skip(1).Sum(Math.Abs);
            double upper=c[0]+magnitude;
            double pressureUpper=k*Math.Max(0,upper);
            if(!Positive(upper)||!Positive(pressureUpper))
                throw new InvalidOperationException("Numerical response envelope unavailable.");
            double bound=k*(c[0]-magnitude); // |Legendre_i*Legendre_j| <= 1 everywhere.
            double soil=0,sx=0,sy=0;
            void AccumulateReaction(double x,double y,double weight)
            {
                Basis(x,y);
                double w=Dot(c,b);
                double q=k*(compressionOnly?Math.Max(w,0):w)*weight;
                soil+=q;sx+=q*x;sy+=q*y;
            }
            if (compressionOnly)
            {
                var (qnodes,qweights)=Gauss(14);
                FourPanels(qnodes,qweights,AccumulateReaction);
            }
            else Integrate(gx,gw,x0,x1,y0,y1,AccumulateReaction);
            var samples=new List<Point>();
            for(int j=0;j<=12;j++) for(int i=0;i<=12;i++)
            {
                double x=x0+i*p.LengthM/12,y=y0+j*p.WidthM/12;
                Basis(x,y);
                double w=Dot(c,b),xx=Dot(c,bx),yy=Dot(c,by),xy=Dot(c,bxy);
                var pt=new Point(x,y,w,k*(compressionOnly?Math.Max(w,0):w),-d*(xx+nu*yy),-d*(yy+nu*xx),-d*(1-nu)*xy);
                if(new[]{pt.DownM,pt.PressureKpa,pt.MxKnMPerM,pt.MyKnMPerM,pt.MxyKnMPerM}.Any(v=>!double.IsFinite(v)))
                    throw new InvalidOperationException("Nonfinite raft response.");
                samples.Add(pt);
            }
            if(!double.IsFinite(soil)||!double.IsFinite(sx)||!double.IsFinite(sy)||
                Math.Abs(soil-applied)>1e-8*applied || Math.Abs(sx-ax)>1e-8*applied*p.LengthM ||
                Math.Abs(sy-ay)>1e-8*applied*p.WidthM)
                throw new InvalidOperationException("Free-edge raft force or origin first moment did not balance.");
            return new Result(samples.AsReadOnly(),applied,soil,soil-applied,sy-ay,sx-ax,compressionOnly?Math.Max(0,bound):bound,0,degree,contactArea,contactAudit,compressionOnly,sx/soil,sy/soil,upper,pressureUpper)
                { EvaluateSolvedField=Evaluate };

            Point Evaluate(double x,double y)
            {
                // Immutable solved coefficients; local arrays permit concurrent demand integrations.
                var (px,dx,ddx)=Legendre(m,2*x/p.LengthM,2/p.LengthM);
                var (py,dy,ddy)=Legendre(m,2*y/p.WidthM,2/p.WidthM);
                double w=0,xx=0,yy=0,xy=0;
                for(int j=0;j<m;j++)
                for(int i=0;i<m;i++)
                {
                    double z=c[j*m+i];
                    w+=z*px[i]*py[j]; xx+=z*ddx[i]*py[j];
                    yy+=z*px[i]*ddy[j]; xy+=z*dx[i]*dy[j];
                }
                return new Point(x,y,w,k*(compressionOnly?Math.Max(w,0):w),
                    -d*(xx+nu*yy),-d*(yy+nu*xx),-d*(1-nu)*xy);
            }

            void Basis(double x,double y)
            {
                var (px,dx,ddx)=Legendre(m,2*x/p.LengthM,2/p.LengthM);
                var (py,dy,ddy)=Legendre(m,2*y/p.WidthM,2/p.WidthM);
                for(int j=0;j<m;j++) for(int i=0;i<m;i++)
                {
                    int z=j*m+i;
                    b[z]=px[i]*py[j]; bx[z]=ddx[i]*py[j]; by[z]=px[i]*ddy[j]; bxy[z]=dx[i]*dy[j];
                }
            }
        }
    }

    private static (double[],double[],double[]) Legendre(int n,double s,double scale)
    {
        var v=new double[n];var d=new double[n];var dd=new double[n];v[0]=1;v[1]=s;d[1]=1;
        for(int i=2;i<n;i++)
        {
            v[i]=((2*i-1)*s*v[i-1]-(i-1)*v[i-2])/i;
            d[i]=((2*i-1)*(v[i-1]+s*d[i-1])-(i-1)*d[i-2])/i;
            dd[i]=((2*i-1)*(2*d[i-1]+s*dd[i-1])-(i-1)*dd[i-2])/i;
        }
        for(int i=0;i<n;i++){ d[i]*=scale; dd[i]*=scale*scale; }
        return(v,d,dd);
    }
    internal static void Integrate(double[] px,double[] pw,double x0,double x1,double y0,double y1,Action<double,double,double> fn)
    {
        for(int j=0;j<px.Length;j++) for(int i=0;i<px.Length;i++)
            fn((x0+x1+(x1-x0)*px[i])/2,(y0+y1+(y1-y0)*px[j])/2,pw[i]*pw[j]*(x1-x0)*(y1-y0)/4);
    }
    internal static (double[],double[]) Gauss(int n)
    {
        var x=new double[n];var w=new double[n];
        for(int i=0;i<n;i++)
        {
            double t=Math.Cos(Math.PI*(i+.75)/(n+.5));
            for(int step=0;step<12;step++)
            {
                var (v,d,_)=Legendre(n+1,t,1);
                double delta=v[n]/d[n];t-=delta;
                if(Math.Abs(delta)<2e-15) break;
                if(step==11) throw new InvalidOperationException("Quadrature root failed.");
            }
            var (_,s,_2)=Legendre(n+1,t,1);x[i]=t;w[i]=2/((1-t*t)*s[n]*s[n]);
        }
        return(x,w);
    }
    private static double[] Cholesky(double[,] a,double[] rhs)
    {
        int n=rhs.Length;
        var f=(double[])rhs.Clone(); var diag=new double[n];
        for(int i=0;i<n;i++)
        {
            if(!Positive(a[i,i])) throw new InvalidOperationException("Raft stiffness diagonal invalid.");
            diag[i]=Math.Sqrt(a[i,i]);
        }
        for(int i=0;i<n;i++)
        {
            f[i]/=diag[i];
            for(int j=0;j<=i;j++) a[i,j]/=diag[i]*diag[j];
        }
        for(int i=0;i<n;i++)
        {
            for(int j=0;j<=i;j++)
            {
                double sum=a[i,j];
                for(int k=0;k<j;k++) sum-=a[i,k]*a[j,k];
                if(i==j)
                {
                    if(!double.IsFinite(sum)||sum<1e-12) throw new InvalidOperationException("Raft stiffness is ill-conditioned.");
                    a[i,j]=Math.Sqrt(sum);
                }
                else a[i,j]=sum/a[j,j];
            }
        }
        for(int i=0;i<n;i++){ for(int j=0;j<i;j++) f[i]-=a[i,j]*f[j]; f[i]/=a[i,i]; }
        for(int i=n-1;i>=0;i--){ for(int j=i+1;j<n;j++) f[i]-=a[j,i]*f[j]; f[i]/=a[i,i]; }
        for(int i=0;i<n;i++) f[i]/=diag[i];
        return f;
    }
    private static double Dot(double[] a,double[] b){double sum=0;for(int i=0;i<a.Length;i++)sum+=a[i]*b[i];return sum;}
    private static bool Positive(double x)=>double.IsFinite(x)&&x>0;
    private static void Validate(Input p)
    {
        if(!Positive(p.LengthM)||!Positive(p.WidthM)||!Positive(p.ThicknessM)||!Positive(p.ElasticModulusKpa)||
            !Positive(p.VerticalSpringKnPerM3)||!double.IsFinite(p.Poisson)||p.Poisson<0||p.Poisson>=.5||
            p.LengthM/p.WidthM is <.5 or >2||p.ThicknessM>Math.Min(p.LengthM,p.WidthM)/20||
            p.Loads is null||p.Loads.Count is <1 or >64)
            throw new ArgumentException("Unsupported rectangular thin raft or unspecified material/spring/load input.");
        foreach(var l in p.Loads)
            if(!double.IsFinite(l.XMinM)||!double.IsFinite(l.XMaxM)||!double.IsFinite(l.YMinM)||!double.IsFinite(l.YMaxM)||
                !double.IsFinite(l.PressureKpa)||!double.IsFinite(l.GradientXKpaPerM)||!double.IsFinite(l.GradientYKpaPerM)||l.XMinM< -p.LengthM/2||l.XMaxM>p.LengthM/2||l.YMinM< -p.WidthM/2||
                l.YMaxM>p.WidthM/2||l.XMinM>=l.XMaxM||l.YMinM>=l.YMaxM)
                throw new ArgumentException("Pressure patch must be finite and lie within centered raft footprint.");
    }
}
