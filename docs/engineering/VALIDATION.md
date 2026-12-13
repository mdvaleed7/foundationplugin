# Validation | 2026-12-13

`dotnet test FoundationDesigner.Tests` passed 7 tests; `dotnet build FoundationDesigner.UI` now succeeds after resolving CS0246. BearingPressureTests: no overburden, centered 600 kN over 3 m by 2 m, both extremes 100 kPa. IS456DesignTests: a uniform 200 kPa over a 2 m wide, 0.8 m projection gives 128 kN m at the face. These are mechanics checks only.

## Limits

P0 HOLD: Core/Calculations/BearingPressureCalculator.cs adds Math.Abs(Fz) to nonnegative weight, so HasUplift cannot detect net uplift under normal positive geometry and densities. It sums absolute moments and compares against a net allowable pressure. No sign convention, net/gross basis or partial-contact method approved. IsSafe is not an acceptance result.
