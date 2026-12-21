using System;
using MathNet.Numerics.LinearAlgebra;

namespace FoundationDesigner.Core.FiniteElement
{
    public sealed class WinklerStripResult
    {
        public double[] NodePositionsM { get; init; } = Array.Empty<double>();
        public double[] DisplacementsM { get; init; } = Array.Empty<double>();
        public double[] RotationsRad { get; init; } = Array.Empty<double>();
        public double[] SoilPressuresKpa { get; init; } = Array.Empty<double>();
        public double[] BendingMomentsKnM { get; init; } = Array.Empty<double>();
        public double[] ShearForcesKn { get; init; } = Array.Empty<double>();
        public double TotalAppliedLoadKn { get; init; }
        public double TotalSpringReactionKn { get; init; }
        public double EquilibriumErrorKn => Math.Abs(TotalAppliedLoadKn - TotalSpringReactionKn);
    }

    /// <summary>
    /// 1D Euler-Bernoulli beam strip on an elastic Winkler foundation (2 DOF/node: w, theta).
    /// Full 2D Kirchhoff/Mindlin plate meshing is explicitly marked not implemented rather than
    /// returning uncoupled point-spring approximations.
    /// </summary>
    public class FEEngine
    {
        public WinklerStripResult SolveWinklerBeamStrip(
            double lengthM,
            double widthM,
            double thicknessM,
            double elasticModulusKpa,
            double soilSubgradeModulusKnPerM3,
            double[] nodalVerticalLoadsKn)
        {
            if (nodalVerticalLoadsKn == null || nodalVerticalLoadsKn.Length < 2)
                throw new ArgumentException("At least 2 nodes are required for a Winkler beam strip.");
            if (lengthM <= 0 || widthM <= 0 || thicknessM <= 0 || elasticModulusKpa <= 0 || soilSubgradeModulusKnPerM3 <= 0)
                throw new ArgumentException("Geometry, elastic modulus, and subgrade modulus must be strictly positive.");

            int numNodes = nodalVerticalLoadsKn.Length;
            int numElems = numNodes - 1;
            double le = lengthM / numElems;
            double I = widthM * Math.Pow(thicknessM, 3) / 12.0;
            double EI = elasticModulusKpa * I;
            double ks = soilSubgradeModulusKnPerM3 * widthM; // kN/m^2 (line spring stiffness)

            int totalDof = numNodes * 2;
            var K = Matrix<double>.Build.Dense(totalDof, totalDof);
            var F = Vector<double>.Build.Dense(totalDof);

            // Standard 2-node Hermitian Euler-Bernoulli element stiffness + consistent Winkler soil matrix
            double c = EI / Math.Pow(le, 3);
            double[,] ke =
            {
                { 12 * c,        6 * le * c,     -12 * c,        6 * le * c },
                { 6 * le * c,    4 * le * le * c, -6 * le * c,   2 * le * le * c },
                { -12 * c,      -6 * le * c,      12 * c,       -6 * le * c },
                { 6 * le * c,    2 * le * le * c, -6 * le * c,   4 * le * le * c }
            };

            double cs = ks * le / 420.0;
            double[,] kw =
            {
                { 156 * cs,       22 * le * cs,      54 * cs,      -13 * le * cs },
                { 22 * le * cs,    4 * le * le * cs, 13 * le * cs,  -3 * le * le * cs },
                { 54 * cs,        13 * le * cs,     156 * cs,      -22 * le * cs },
                { -13 * le * cs,  -3 * le * le * cs, -22 * le * cs,  4 * le * le * cs }
            };

            for (int e = 0; e < numElems; e++)
            {
                int[] map = { 2 * e, 2 * e + 1, 2 * (e + 1), 2 * (e + 1) + 1 };
                for (int r = 0; r < 4; r++)
                    for (int col = 0; col < 4; col++)
                        K[map[r], map[col]] += ke[r, col] + kw[r, col];
            }

            double sumApplied = 0;
            for (int i = 0; i < numNodes; i++)
            {
                F[2 * i] = nodalVerticalLoadsKn[i];
                sumApplied += nodalVerticalLoadsKn[i];
            }

            var U = K.Solve(F);

            var positions = new double[numNodes];
            var w = new double[numNodes];
            var theta = new double[numNodes];
            var q = new double[numNodes];
            var M = new double[numNodes];
            var V = new double[numNodes];

            for (int i = 0; i < numNodes; i++)
            {
                positions[i] = i * le;
                w[i] = U[2 * i];
                theta[i] = U[2 * i + 1];
                q[i] = soilSubgradeModulusKnPerM3 * w[i]; // kPa
            }

            // Integrate total vertical spring reaction using exact trapezoidal/Hermitian consistent integral:
            // Consistent load vector for uniform unit displacement is ks*le/2 at each end + ks*le^2/12*(theta_i - theta_j).
            double sumSpring = 0;
            for (int e = 0; e < numElems; e++)
            {
                sumSpring += ks * (0.5 * le * (w[e] + w[e + 1]) + (le * le / 12.0) * (theta[e] - theta[e + 1]));

                // Element end shears & moments from elastic beam matrix ke * u_e
                double[] ue = { U[2 * e], U[2 * e + 1], U[2 * (e + 1)], U[2 * (e + 1) + 1] };
                double vStart = ke[0, 0] * ue[0] + ke[0, 1] * ue[1] + ke[0, 2] * ue[2] + ke[0, 3] * ue[3];
                double mStart = ke[1, 0] * ue[0] + ke[1, 1] * ue[1] + ke[1, 2] * ue[2] + ke[1, 3] * ue[3];
                double vEnd = -(ke[2, 0] * ue[0] + ke[2, 1] * ue[1] + ke[2, 2] * ue[2] + ke[2, 3] * ue[3]);
                double mEnd = -(ke[3, 0] * ue[0] + ke[3, 1] * ue[1] + ke[3, 2] * ue[2] + ke[3, 3] * ue[3]);

                if (e == 0)
                {
                    V[0] = vStart;
                    M[0] = -mStart;
                }
                V[e + 1] = vEnd;
                M[e + 1] = -mEnd;
            }

            return new WinklerStripResult
            {
                NodePositionsM = positions,
                DisplacementsM = w,
                RotationsRad = theta,
                SoilPressuresKpa = q,
                BendingMomentsKnM = M,
                ShearForcesKn = V,
                TotalAppliedLoadKn = sumApplied,
                TotalSpringReactionKn = sumSpring
            };
        }

        public void SolvePlateOnElasticFoundation(int numNodes, double soilSubgradeModulus, double[] forces)
        {
            throw new NotSupportedException(
                "2D Kirchhoff/Mindlin plate-on-Winkler meshing is not yet implemented. " +
                "Use SolveWinklerBeamStrip(...) for verified 1D Euler-Bernoulli strip analysis.");
        }
    }
}
