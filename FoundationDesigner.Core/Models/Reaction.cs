namespace FoundationDesigner.Core.Models
{
    public class Reaction
    {
        public string Node { get; set; } = string.Empty;
        public string LoadCombination { get; set; } = string.Empty;
        public LoadCombinationType CombinationType { get; set; } = LoadCombinationType.Unknown;
        public bool HasExplicitCombinationType =>
            CombinationType is LoadCombinationType.Service or LoadCombinationType.Ultimate;
        // Action on the footing, kN: positive compression, negative uplift.
        // Importers must normalize the source convention before constructing this vector.
        public double Fz { get; set; }
        public bool IsCompressive => double.IsFinite(Fz) && Fz > 0;
        public bool IsFiniteVector => double.IsFinite(Fx) && double.IsFinite(Fy) && double.IsFinite(Fz) &&
            double.IsFinite(Mx) && double.IsFinite(My) && double.IsFinite(Mz);
        public double Fx { get; set; } // Shear X (kN)
        public double Fy { get; set; } // Shear Y (kN)
        public double Mx { get; set; } // Moment X (kN-m)
        public double My { get; set; } // Moment Y (kN-m)
        public double Mz { get; set; } // Torsion (kN-m)
    }
}
