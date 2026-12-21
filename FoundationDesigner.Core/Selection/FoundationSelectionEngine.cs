using System;
using System.Collections.Generic;
using System.Linq;
using FoundationDesigner.Core.Models;

namespace FoundationDesigner.Core.Selection
{
    public enum FoundationType
    {
        Isolated,
        CombinedRectangular,
        CombinedTrapezoidal,
        Strap,
        Strip,
        Raft,
        Unknown
    }

    public class FoundationDecision
    {
        public FoundationType SelectedType { get; set; }
        public string Justification { get; set; } = string.Empty;
        public List<Column> Columns { get; set; } = new();
    }

    public class FoundationSelectionEngine
    {
        public FoundationDecision SelectFoundationSystem(List<Column> cluster)
        {
            if (cluster == null || !cluster.Any())
                return new FoundationDecision { SelectedType = FoundationType.Unknown, Justification = "Empty cluster." };

            if (cluster.Any(c => c.Reactions.Count == 0 || c.Reactions.Any(r => !r.IsCompressive)))
                return new FoundationDecision { SelectedType = FoundationType.Unknown, Columns = cluster,
                    Justification = "Missing or non-compressive reactions require manual review." };

            if (cluster.Count == 1)
            {
                return new FoundationDecision
                {
                    SelectedType = FoundationType.Isolated,
                    Columns = cluster,
                    Justification = "Single isolated column with no overlap detected."
                };
            }

            if (cluster.Count == 2)
            {
                // Logic to differentiate between Combined and Strap
                var c1 = cluster[0];
                var c2 = cluster[1];
                double distance = Math.Sqrt(Math.Pow(c1.X - c2.X, 2) + Math.Pow(c1.Y - c2.Y, 2));

                // Heuristic: If distance is large relative to required footing sizes, use Strap.
                // Otherwise use Combined. For now, assume a threshold distance of 3.0m.
                if (distance > 3.0)
                {
                    return new FoundationDecision
                    {
                        SelectedType = FoundationType.Strap,
                        Columns = cluster,
                        Justification = $"Columns are spaced {distance:F2}m apart (>3.0m). Combined footing would require excessive concrete. Selected Strap footing."
                    };
                }
                else
                {
                    // Check if loads are highly asymmetric to decide Rectangular vs Trapezoidal
                    double p1 = c1.Reactions.Max(r => r.Fz);
                    double p2 = c2.Reactions.Max(r => r.Fz);
                    double ratio = Math.Max(p1, p2) / (Math.Min(p1, p2) + 0.001);

                    if (ratio > 1.5)
                    {
                        return new FoundationDecision
                        {
                            SelectedType = FoundationType.CombinedTrapezoidal,
                            Columns = cluster,
                            Justification = $"Columns are close ({distance:F2}m) but have asymmetric loads (ratio {ratio:F2}). Selected Combined Trapezoidal to balance bearing pressure."
                        };
                    }
                    else
                    {
                        return new FoundationDecision
                        {
                            SelectedType = FoundationType.CombinedRectangular,
                            Columns = cluster,
                            Justification = $"Columns are close ({distance:F2}m) with similar loads. Selected Combined Rectangular."
                        };
                    }
                }
            }

            // More than 2 columns intersecting
            if (cluster.Count <= 5)
            {
                 return new FoundationDecision
                 {
                     SelectedType = FoundationType.Strip,
                     Columns = cluster,
                     Justification = $"{cluster.Count} columns intersecting in a line. Selected Strip footing."
                 };
            }
            
            return new FoundationDecision
            {
                SelectedType = FoundationType.Raft,
                Columns = cluster,
                Justification = $"{cluster.Count} columns intersecting densely. Selected Raft foundation."
            };
        }
    }
}
