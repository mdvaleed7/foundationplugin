namespace FoundationDesigner.Core.Models
{
    public class BearingPressureResult
    {
        public double MaxPressure { get; set; }
        public double MinPressure { get; set; }
        public double AveragePressure { get; set; }
        public bool IsSafe { get; set; }
        public bool HasTension { get; set; }
        public bool HasUplift { get; set; }
        
        // P / A
        public double DirectPressure { get; set; }
        // (Mx * y) / Ix
        public double BendingPressureX { get; set; }
        // (My * x) / Iy
        public double BendingPressureY { get; set; }
    }
}
