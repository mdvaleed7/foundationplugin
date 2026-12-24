namespace FoundationDesigner.Core.FiniteElement;

public enum RigidContactStatus { InvalidInput, ContactLoss, EquilibriumFailure, FullContact }

/// <summary>
/// Required upward soil resultant, and its right-hand moments about centered global axes,
/// at the footing/soil plane. These are not moments applied to the footing by the column.
/// </summary>
public sealed record RigidFootingContactInput(double LengthXM, double WidthYM, double VerticalReactionKn,
    double SoilReactionMomentXKnM, double SoilReactionMomentYKnM, double SubgradeModulusKnPerM3);

public readonly record struct RigidContactSample(double XM, double YM, double PressureKpa, double DownwardDisplacementM);

public sealed class RigidFootingContactResult
{
    private readonly RigidFootingContactInput _input;
    private readonly double _q0, _qx, _qy;

    internal RigidFootingContactResult(RigidFootingContactInput input, RigidContactStatus status, string reason,
        double q0 = double.NaN, double qx = double.NaN, double qy = double.NaN,
        double pMin = double.NaN, double pMax = double.NaN,
        double verticalResidual = double.NaN, double momentXResidual = double.NaN, double momentYResidual = double.NaN)
    {
        _input = input;
        (_q0, _qx, _qy) = (q0, qx, qy);
        Status = status;
        Reason = reason;
        TrialMinPressureKpa = pMin;
        TrialMaxPressureKpa = pMax;
        VerticalResidualKn = verticalResidual;
        MomentXResidualKnM = momentXResidual;
        MomentYResidualKnM = momentYResidual;
    }

    public RigidContactStatus Status { get; }
    public string Reason { get; }
    // For contact loss these are rejected full-contact elastic trial values, NOT physical soil pressure.
    public double TrialMinPressureKpa { get; }
    public double TrialMaxPressureKpa { get; }
    public double VerticalResidualKn { get; }
    public double MomentXResidualKnM { get; }
    public double MomentYResidualKnM { get; }

    public RigidContactSample Sample(double xM, double yM)
    {
        if (Status != RigidContactStatus.FullContact)
            throw new InvalidOperationException("No accepted full-contact pressure field is available.");
        if (!double.IsFinite(xM) || !double.IsFinite(yM) ||
            Math.Abs(xM) > _input.LengthXM / 2 || Math.Abs(yM) > _input.WidthYM / 2)
            throw new ArgumentOutOfRangeException(nameof(xM), "Sample coordinates must be finite and inside the footing.");
        double q = _q0 + _qx * xM + _qy * yM;
        return new RigidContactSample(xM, yM, q, q / _input.SubgradeModulusKnPerM3);
    }
}

/// <summary>
/// Exact affine pressure for a rigid rectangular footing on uniform Winkler support, full contact only.
/// No flexible-plate response, partial contact, bearing capacity or calculated geotechnical settlement.
/// </summary>
public static class RigidFootingContact
{
    public static RigidFootingContactResult Solve(RigidFootingContactInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (l, b, v, mx, my, ks) = input;
        if (!Positive(l) || !Positive(b) || !Positive(v) || !Positive(ks) ||
            !double.IsFinite(mx) || !double.IsFinite(my))
            return new(input, RigidContactStatus.InvalidInput, "Require finite positive dimensions, compression and stiffness, and finite signed moments.");

        double area = l * b;
        double ix = area * b * b / 12, iy = area * l * l / 12;
        double q0 = v / area, qx = -my / iy, qy = mx / ix;
        double halfL = l / 2, halfB = b / 2;
        double excursion = Math.Abs(qx) * halfL + Math.Abs(qy) * halfB;
        double min = q0 - excursion, max = q0 + excursion;
        if (!Positive(area) || !Positive(ix) || !Positive(iy) || !Positive(q0) || !Positive(max) ||
            !Positive(halfL) || !Positive(halfB) || !double.IsFinite(min) || !double.IsFinite(max / ks))
            return new(input, RigidContactStatus.InvalidInput, "Computed area, section properties, pressure or displacement is outside the finite range.");

        if (min <= 1e-10 * Math.Max(1, max))
            return new(input, RigidContactStatus.ContactLoss,
                "Trial full-contact pressure reaches zero/tension or is numerically indistinguishable from zero. Partial contact not solved.",
                pMin: min, pMax: max);

        // Independent two-by-two Gauss quadrature of the pressure field and its first moments.
        // A vertical force at (x,y) contributes Mx=+y*Rz, My=-x*Rz.
        double sum = 0, sumMx = 0, sumMy = 0;
        double dx = halfL / Math.Sqrt(3), dy = halfB / Math.Sqrt(3);
        foreach (int sx in new[] { -1, 1 })
        foreach (int sy in new[] { -1, 1 })
        {
            double x = sx * dx, y = sy * dy;
            double force = (q0 + qx * x + qy * y) * (area / 4);
            sum += force;
            sumMx += y * force;
            sumMy -= x * force;
        }

        double ev = sum - v, ex = sumMx - mx, ey = sumMy - my;
        if (!Closes(ev, v) || !Closes(ex, Math.Max(Math.Abs(mx), v * halfB)) ||
            !Closes(ey, Math.Max(Math.Abs(my), v * halfL)))
            return new(input, RigidContactStatus.EquilibriumFailure, "Independent quadrature did not close equilibrium.",
                pMin: min, pMax: max, verticalResidual: ev, momentXResidual: ex, momentYResidual: ey);

        return new(input, RigidContactStatus.FullContact,
            "Rigid, uniform Winkler full-contact equilibrium only; no geotechnical limit-state approval.",
            q0, qx, qy, min, max, ev, ex, ey);
    }

    private static bool Positive(double x) => double.IsFinite(x) && x > 0;
    private static bool Closes(double residual, double scale) =>
        double.IsFinite(residual) && double.IsFinite(scale) && Math.Abs(residual) <= 1e-9 * Math.Max(1, Math.Abs(scale));
}
