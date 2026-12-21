# Validation | 2026-12-13

`dotnet test FoundationDesigner.Tests` passed 7 tests; `dotnet build FoundationDesigner.UI` now succeeds after resolving CS0246. BearingPressureTests: no overburden, centered 600 kN over 3 m by 2 m, both extremes 100 kPa. IS456DesignTests: a uniform 200 kPa over a 2 m wide, 0.8 m projection gives 128 kN m at the face. These are mechanics checks only.

## Limits

**Signed bearing (5ca788c baseline).** Four new cases initially failed. Now 14 tests pass and the WPF build succeeds. Independent service equilibrium: a centered 3 x 2 m footing with 0.5 m each at 25 and 15 kN/m3 adds 75 + 45 = 120 kN. Fz = -150, -120, -60, +60 kN gives -5, 0, 10, 30 kPa respectively. Only the first has net uplift; none of the upward inputs can be approved automatically. With no weight, +600 kN and Mx = 240 kN m, Zx = 2 m3 gives 100 +/- 120 kPa, edge tension without net uplift. Checks to 8 decimal places. Failed searches must not return an unchecked result.

Static mechanics only; no jurisdictional formula or amendment changed. Negative elastic pressures flag loss of contact, not actual tensile soil resistance. Estimated average density, sum of absolute moment components, assumed full contact and comparison with net allowable pressure remain preliminary. No ETABS sign mapping, net/gross reconciliation, partial-contact solution or acceptance verified.

**Engineering audit fixes (2026-12-20):**
- IS 456:2000 Cl. 31.6.3.1 punching shear aspect ratio factor `ks = min(1.0, 0.5 + min(colL, colW)/max(colL, colW))` fixed so `colWidth > colLength` (e.g., 0.3 m × 0.9 m, `ks = 0.8333`) is no longer unconservatively capped to `1.0`.
- `CheckSliding` and `CheckOverturning` now evaluate `Math.Abs` of signed lateral shear/overturning moment and reject non-positive vertical load or stabilizing moment.
- `CalculateRequiredAst` / `TryCalculateRequiredAst` applies IS 456:2000 Cl. 38.1 `xu,max/d` (`0.53` Fe250, `0.48` Fe415, `0.46` Fe500) and Cl. 26.5.2.1 minimum steel (`0.15%` mild steel, `0.12%` HYSD).
- `FootingOptimizer` no longer aborts when shallow trial `D = 0.30 m` is over-reinforced; ultimate punching shear uses net average factored upward soil pressure (`u.Fz / A`) instead of gross peak pressure, and flexure/one-way shear use net maximum factored pressure (excluding locally balanced self-weight).
- `FootingSizer` targets the axis with larger `BendingPressureX`/`BendingPressureY` (including shear-induced `V*Df` overturning moments) on edge tension.
- All 19 xUnit tests pass with 0 compiler warnings.

**OptiStruct Master QA overhaul (`audit/optistruct-master-qa`, 2026-12-21):**
- Removed 5 dead scaffold files (`Class1.cs` × 4, `UnitTest1.cs`).
- Added `FootingDesignEvaluator` with IS 456:2000 Table 19 `CalculateTauC`, Table 20 `CalculateTauCMax`, bar layout selector, and transparent `PASS`/`FAIL`/`NOT APPLICABLE`/`NOT CHECKED` utilization reporting.
- Replaced broken point-spring FEA stub in `FEEngine` with verified 2-DOF/node Hermitian Euler-Bernoulli 1D Winkler beam strip (`SolveWinklerBeamStrip`, global vertical equilibrium error `< 1e-6 kN`); `SolvePlateOnElasticFoundation` now explicitly throws `NotSupportedException`.
- Fixed `DrawingGenerator.GeneratePlan` column centering relative to cluster centroid (preventing global-coordinate column overflow outside the footing outline), added critical punching perimeter `(c+d)` and plan dimension callouts.
- Replaced hardcoded `"found to be safe"` PDF string in `ReportGenerator` with full QuestPDF verification table showing actual `PASS`/`FAIL`/`N/A`/`NOT CHECKED` outcomes, URs, rebar callouts, quantities, warnings, limitations, UTC timestamp, and data origin.
- Upgraded `FoundationDesigner.UI` from placeholder tab strings to an interactive WPF engineering workspace with live footing plan & bearing pressure canvas, editable reaction grid, auto-sizing, cost optimization, IS 456 checks tab, 1D Winkler strip FEA tab, and DXF/PDF export — explicitly flagging offline Demo/Manual input origin.
- Added GitHub Actions CI (`.github/workflows/ci.yml`) and 10 new xUnit tests covering Table 19 shear, evaluator PASS/FAIL/NOT CHECKED, Winkler strip equilibrium & symmetry, combined footing sizing, DXF coordinate readback, and QuestPDF output integrity.
