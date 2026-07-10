using System;
using Xunit;
using FoundationDesigner.Core.Calculations;

namespace FoundationDesigner.Tests
{
    public class IS456DesignTests
    {
        [Fact]
        public void CalculateBendingMoment_ReturnsCorrectValue()
        {
            var design = new IS456Design();
            double pressure = 200; // kN/m2
            double length = 2.0; // m
            double colDim = 0.4; // m
            double width = 2.0; // m

            // Cantilever length = (2 - 0.4)/2 = 0.8m
            // Moment = 200 * 2 * (0.8^2)/2 = 400 * 0.64 / 2 = 128 kN-m
            double moment = design.CalculateBendingMoment(pressure, length, colDim, width);

            Assert.Equal(128.0, moment, 3);
        }

        [Fact]
        public void CheckPunchingShear_ReturnsSafe_WhenForceIsLow()
        {
            var design = new IS456Design();
            double axial = 1500; // kN
            double pressure = 300; // kN/m2
            double colL = 0.4;
            double colW = 0.4;
            double effD = 0.45; // m
            double fck = 25; // MPa

            // tc = 0.25 * sqrt(25) = 1.25 N/mm2
            // ks = 1.0 (square col)
            // Allowable = 1.25 N/mm2
            // Perimeter = 2 * (0.85 + 0.85) = 3.4m
            // Area = 0.85 * 0.85 = 0.7225 m2
            // Punching force = 1500 - (300 * 0.7225) = 1500 - 216.75 = 1283.25 kN
            // tau = 1283.25 * 1000 / (3.4 * 1000 * 0.45 * 1000) = 1283250 / 1530000 = 0.838 N/mm2
            // 0.838 <= 1.25 -> Safe

            bool isSafe = design.CheckPunchingShear(axial, pressure, colL, colW, effD, fck);
            
            Assert.True(isSafe);
        }
    }
}
