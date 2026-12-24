namespace FoundationDesigner.Tests.Qualification;

// Experimental simply-supported thin plate on a prescribed uniform bilateral linear spring field.
// Only manufactured full-interior-compression cases qualify; no production callers.
internal static class WinklerExperiment
{
    internal sealed record Result(double W, double Mx, double My, double Soil, double Edge, double Load, double Residual);
    internal static Result Solve(int cells, double l, double b, double d, double nu, double k,
        Func<double,double,double> load, int iterations = 12000)
    {
        if (cells is < 4 or > 64 || cells % 2 != 0 || iterations is < 1 or > 12000 ||
            !Positive(l) || !Positive(b) || !Positive(d) || !Positive(k) ||
            l / b is < .5 or > 2 || !double.IsFinite(nu) || nu < 0 || nu >= .5)
            throw new ArgumentOutOfRangeException(nameof(cells), "Unsupported experimental input.");
        int n = cells - 1, count = n * n;
        double hx = l / cells, hy = b / cells, cx = 1 / (hx * hx), cy = 1 / (hy * hy), shift = k / d;
        if (!Positive(cx) || !Positive(cy) || !Positive(shift) || !Positive(hx * hy))
            throw new ArgumentOutOfRangeException(nameof(k));
        var rhs = new double[count];
        for (int i = 0; i < count; i++)
            rhs[i] = load((i % n + 1) * hx, (i / n + 1) * hy) / d;
        double rhs2 = Dot(rhs,rhs);
        if (!Positive(rhs2)) throw new ArgumentOutOfRangeException(nameof(load));
        var w = new double[count]; var temp = new double[count]; var ap = new double[count];
        var r = (double[])rhs.Clone(); var p = (double[])rhs.Clone();
        var rr = rhs2; var residual = double.PositiveInfinity;
        for (int step = 0; step < iterations; step++)
        {
            Apply(p, ap);
            double curvature = Dot(p, ap);
            if (!Positive(curvature)) throw new InvalidOperationException("Lost operator positivity.");
            double alpha = rr / curvature;
            for (int j = 0; j < count; j++) { w[j] += alpha * p[j]; r[j] -= alpha * ap[j]; }
            double next = Dot(r,r);
            if (!double.IsFinite(next)) throw new InvalidOperationException("Nonfinite residual.");
            if (next <= 1e-20 * rhs2)
            {
                Apply(w, ap);
                for (int j = 0; j < count; j++) ap[j] -= rhs[j];
                residual = Math.Sqrt(Dot(ap, ap) / rhs2);
                break;
            }
            for (int j = 0; j < count; j++) p[j] = r[j] + next / rr * p[j];
            rr = next;
        }
        if (!double.IsFinite(residual) || residual > 5e-10)
            throw new InvalidOperationException("Direct residual gate failed.");
        if (w.Any(a => !Positive(a) || !Positive(a*k)))
            throw new InvalidOperationException("Full interior compression not demonstrated.");
        int c = (n * n) / 2;
        double xx = cx * (w[c-1] - 2*w[c] + w[c+1]), yy = cy * (w[c-n] - 2*w[c] + w[c+n]);
        double mx = -d * (xx + nu*yy), my = -d * (yy + nu*xx);
        // Summed boundary flux of u=-laplacian(w), i.e. net vertical edge support reaction.
        Laplacian(w, temp);
        double edge = 0;
        for (int j = 0; j < n; j++)
            edge += d * ((temp[j*n] + temp[j*n+n-1])*hy/hx + (temp[j] + temp[(n-1)*n+j])*hx/hy);
        double soil = k*w.Sum()*hx*hy, q = d*rhs.Sum()*hx*hy;
        double scale = d*rhs.Sum(Math.Abs)*hx*hy;
        if (!Positive(soil) || !Positive(scale) || !double.IsFinite(edge) || !double.IsFinite(q) ||
            !double.IsFinite(mx) || !double.IsFinite(my) || Math.Abs(soil + edge - q) > 1e-8 * Math.Max(1,scale))
            throw new InvalidOperationException("Discrete vertical equilibrium did not close.");
        return new Result(w[c], mx, my, soil, edge, q, residual);
        void Apply(double[] a, double[] f)
        {
            // A is the negative Dirichlet Laplacian; operator is A*A+(k/D)*I.
            Laplacian(a,temp); Laplacian(temp,f);
            for (int j=0;j<count;j++) f[j] += shift*a[j];
        }
        void Laplacian(double[] a,double[] f)
        {
            for (int i=0;i<count;i++)
            {
                int x=i%n, y=i/n;
                f[i] = 2*(cx+cy)*a[i]-cx*((x==0?0:a[i-1])+(x==n-1?0:a[i+1]))
                    -cy*((y==0?0:a[i-n])+(y==n-1?0:a[i+n]));
            }
        }
    }
    private static bool Positive(double x) => double.IsFinite(x) && x > 0;
    private static double Dot(double[] a, double[] b)
    {
        double sum=0; for(int i=0;i<a.Length;i++) sum+=a[i]*b[i]; return sum;
    }
}
