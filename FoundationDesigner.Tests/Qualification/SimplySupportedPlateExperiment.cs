namespace FoundationDesigner.Tests.Qualification;

/// <summary>
/// Experimental test-only 2D Kirchhoff plate; simply supported on four edges, uniform load,
/// homogeneous elastic thin plate, no soil. Not a project-analysis or production solver.
/// </summary>
internal static class SimplySupportedPlateExperiment
{
    internal sealed record System(double LengthM, double WidthM, double ThicknessM,
        double ModulusKpa, double Poisson, double LoadKpa);
    internal sealed record Result(double CentreDownM, double FirstResidual, double SecondResidual);

    internal static Result Solve(System p, int cells, int maxIterations = 12000)
    {
        if (cells is < 4 or > 64 || cells % 2 != 0 || maxIterations is < 1 or > 12000 ||
            !Pos(p.LengthM) || !Pos(p.WidthM) || !Pos(p.ThicknessM) ||
            !Pos(p.ModulusKpa) || !Pos(p.LoadKpa) ||
            p.LengthM / p.WidthM is < 0.5 or > 2 ||
            p.ThicknessM > Math.Min(p.LengthM, p.WidthM) / 20 ||
            !double.IsFinite(p.Poisson) || p.Poisson < 0 || p.Poisson >= 0.5)
            throw new ArgumentOutOfRangeException(nameof(p), "Unsupported thin-plate benchmark parameters.");

        double d = p.ModulusKpa * Math.Pow(p.ThicknessM, 3) / (12 * (1 - p.Poisson * p.Poisson));
        double cx = Math.Pow(cells / p.LengthM, 2), cy = Math.Pow(cells / p.WidthM, 2);
        if (!Pos(d) || !Pos(cx) || !Pos(cy) || !Pos(p.LoadKpa / d))
            throw new ArgumentOutOfRangeException(nameof(p), "Nonfinite stiffness, mesh or load ratio.");
        int width = cells - 1;
        int count = width * width;

        // For straight simply supported edges w=0 and ∇²w=0.
        // Split D∇⁴w=q into -∇²u=q/D, then -∇²w=u, both homogeneous Dirichlet.
        var (u, e1) = SolvePoisson(Enumerable.Repeat(p.LoadKpa / d, count).ToArray(), width, cx, cy, maxIterations);
        var (w, e2) = SolvePoisson(u, width, cx, cy, maxIterations);
        int middle = cells / 2 - 1;
        double centre = w[middle * width + middle];
        if (!Pos(centre))
            throw new InvalidOperationException("No finite downward centre displacement.");
        return new Result(centre, e1, e2);
    }

    private static (double[] Field, double Residual) SolvePoisson(double[] rhs, int width,
        double cx, double cy, int maxIterations)
    {
        const double tol = 1e-10;
        var x = new double[rhs.Length];
        var r = (double[])rhs.Clone();
        var p = (double[])rhs.Clone();
        var ap = new double[rhs.Length];
        double rhsSquared = Dot(rhs, rhs);
        if (!Pos(rhsSquared))
            throw new InvalidOperationException("RHS norm out of range.");
        double rr = rhsSquared;
        for (int i = 0; i < maxIterations; i++)
        {
            Apply(p, ap, width, cx, cy);
            double curvature = Dot(p, ap);
            if (!Pos(curvature))
                throw new InvalidOperationException("Discrete operator positivity or finite range was lost.");
            double alpha = rr / curvature;
            for (int j = 0; j < rhs.Length; j++)
            {
                x[j] += alpha * p[j];
                r[j] -= alpha * ap[j];
            }
            double next = Dot(r, r);
            if (!double.IsFinite(next))
                throw new InvalidOperationException("Residual is nonfinite.");
            if (next <= tol * tol * rhsSquared)
            {
                // Re-evaluate against the actual discrete equations, not the CG recurrence only.
                Apply(x, ap, width, cx, cy);
                for (int j = 0; j < rhs.Length; j++) ap[j] -= rhs[j];
                double rel = Math.Sqrt(Dot(ap, ap) / rhsSquared);
                if (!double.IsFinite(rel) || rel > 5 * tol)
                    throw new InvalidOperationException("Direct discrete residual did not close.");
                return (x, rel);
            }
            double beta = next / rr;
            for (int j = 0; j < rhs.Length; j++) p[j] = r[j] + beta * p[j];
            rr = next;
        }
        throw new InvalidOperationException("Experimental plate did not converge; no result returned.");
    }

    private static void Apply(double[] field, double[] result, int n, double cx, double cy)
    {
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            int i = y * n + x;
            result[i] = 2 * (cx + cy) * field[i]
                - cx * ((x == 0 ? 0 : field[i - 1]) + (x + 1 == n ? 0 : field[i + 1]))
                - cy * ((y == 0 ? 0 : field[i - n]) + (y + 1 == n ? 0 : field[i + n]));
        }
    }

    private static double Dot(double[] a, double[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    private static bool Pos(double x) => double.IsFinite(x) && x > 0;
}
