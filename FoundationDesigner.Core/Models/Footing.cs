namespace FoundationDesigner.Core.Models
{
    public class Footing
    {
        public string Id { get; set; } = string.Empty;
        
        // Geometry (meters)
        public double LengthX { get; set; }
        public double WidthY { get; set; }
        public double Thickness { get; set; }
        
        // Column (meters)
        public double ColumnLengthX { get; set; }
        public double ColumnWidthY { get; set; }
        
        // Material Properties
        public double ConcreteGrade { get; set; } // fck in MPa
        public double SteelGrade { get; set; } // fy in MPa
        public double ClearCover { get; set; } // meters
        
        // Soil Properties
        public double NetAllowableBearingCapacity { get; set; } // kN/m2
        public double SoilDensity { get; set; } // kN/m3
        public double ConcreteDensity { get; set; } = 25.0; // kN/m3
        public double DepthOfFoundation { get; set; } // meters
    }
}
