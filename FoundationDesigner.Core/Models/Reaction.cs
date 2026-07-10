namespace FoundationDesigner.Core.Models
{
    public class Reaction
    {
        public string Node { get; set; }
        public string LoadCombination { get; set; }
        public double Fz { get; set; } // Axial Load (kN)
        public double Fx { get; set; } // Shear X (kN)
        public double Fy { get; set; } // Shear Y (kN)
        public double Mx { get; set; } // Moment X (kN-m)
        public double My { get; set; } // Moment Y (kN-m)
        public double Mz { get; set; } // Torsion (kN-m)
    }
}
