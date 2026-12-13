# Validation | 2026-12-13

`dotnet test FoundationDesigner.Tests` passed 7 tests; `dotnet build FoundationDesigner.UI` now succeeds after resolving CS0246. BearingPressureTests: no overburden, centered 600 kN over 3 m by 2 m, both extremes 100 kPa. IS456DesignTests: a uniform 200 kPa over a 2 m wide, 0.8 m projection gives 128 kN m at the face. These are mechanics checks only.

## Limits

**Signed bearing (5ca788c baseline).** Four new cases initially failed. Now 14 tests pass and the WPF build succeeds. Independent service equilibrium: a centered 3 x 2 m footing with 0.5 m each at 25 and 15 kN/m3 adds 75 + 45 = 120 kN. Fz = -150, -120, -60, +60 kN gives -5, 0, 10, 30 kPa respectively. Only the first has net uplift; none of the upward inputs can be approved automatically. With no weight, +600 kN and Mx = 240 kN m, Zx = 2 m3 gives 100 +/- 120 kPa, edge tension without net uplift. Checks to 8 decimal places. Failed searches must not return an unchecked result.

Static mechanics only; no jurisdictional formula or amendment changed. Negative elastic pressures flag loss of contact, not actual tensile soil resistance. Estimated average density, sum of absolute moment components, assumed full contact and comparison with net allowable pressure remain preliminary. No ETABS sign mapping, net/gross reconciliation, partial-contact solution or acceptance verified.
