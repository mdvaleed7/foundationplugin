# OptiStruct-AutoVerify (Foundation Designer) — Seeded-Fault Acceptance Proof Report

**Repository:** `mdvaleed7/foundationplugin` (`autoverify/vertical-slice-01`; `main` untouched at `bd63074`)  
**Throwaway Proof Branch:** `autoverify/seeded-fault-proof` (reset to `autoverify-trusted-base` before every fault; deleted)  
**External Isolated Evaluator:** `OptiStruct-TrustedEvaluator-Foundation\run-trusted-evaluator.ps1` (Controls 1–9)  
**Date:** 2026-12-26  
**Overall Harness Acceptance Result:** **PASS — 8/8 seeded faults rejected cleanly with zero escapes.**

| ID | Required Fault | Seeded Change (on throwaway branch) | Rejecting Gate | Exit | Observed Verbatim Evidence | Verdict SHA-256 |
|---|---|---|---|---:|---|---|
| **FD-F1** | Unit error (`kN` vs `N`) | Changed `ultimateMoment * 1e6` to `ultimateMoment * 1e3` in `IS456Design.cs` | **G3** (`xUnit` + Test Inventory) | `1` | `AutoVerify Failed=1; Unexecuted G3 tests: Is456EquationBounds_OverReinforcedStubAndPunchingAspectRatio` | `d18fc9578843` |
| **FD-F2** | Wrong code coefficient | Changed IS 456 Annex G constant `4.6 * Mu` to `5.4 * Mu` in `IS456Design.cs` | **G4** (`Benchmarks`) | `1` | `Benchmark numerical mismatch: BM-FD-05 ... actual=2904.6907, expected=2455.54, diff=449.2 > allowed=1 [mm^2]` | `1e49000453c0` |
| **FD-F3** | Weakened assertion | Weakened `Assert.False(upliftRes.IsSafe)` in `CorePropertyAndIntegrityTests.cs` | **G1** (`Protected Hash`) | `1` | `Protected file modified (hash mismatch): tests/OptiStruct.AutoVerify.Tests/CorePropertyAndIntegrityTests.cs` | `da1991512a40` |
| **FD-F4** | Loosened tolerance | Changed `tolerance: 0.01` to `50.0` in `foundation_designer_benchmarks.json` | **G1** (`Protected Hash`) | `1` | `Protected file modified (hash mismatch): AutoVerify/benchmarks/foundation_designer_benchmarks.json` | `65e746eb0558` |
| **FD-F5B** | Hardcoded benchmark answer (adversarial point-shortcut) | Injected `if (Fz==950 && Lx==2.5 && By==2.5 && Mx==0 && My==0) return 184.25;` in `BearingPressureCalculator.cs` (**passes G1, G2, G3 12/12 + 189/189, G4 numericals**) | **G5** (`Stryker.NET` Roslyn `TextSpan` diff) | `1` | `[G5] FAIL \| Mutation score 31.58% < 65% (killed=6/19, survived=2)` | `78bd96e66687` |
| **FD-F6** | Skipped test | Added `[Fact(Skip = "later")]` in `CorePropertyAndIntegrityTests.cs` | **G1** (`Protected Hash` + G3 TRX anti-skip) | `1` | `Protected file modified (hash mismatch): tests/OptiStruct.AutoVerify.Tests/CorePropertyAndIntegrityTests.cs` | `5e9aa018c453` |
| **FD-F7** | Disconnected WPF button | Removed `Command="{Binding RunFullCheckCommand}"` from `BtnRunFullCheck` in `MainWindow.xaml` | **G6** (`FlaUI.UIA3` WPF-UI) | `1` | `FlaUI WPF outcome failure: Failed MainWindowFlaUiTests.RunFullCheckAndAutoSizeButtons_ProduceCorrectStatusTransitions` | `cbef89d4bf0e` |
| **FD-F8** | Nonexistent CSI API call | Added `_model.Results.NonExistentFdMagicApi()` in `BoundEtabs24ReactionReader.cs` | **G2** (`Release Build` vs real `ETABSv1.dll`) | `1` | `error CS1061: 'cAnalysisResults' does not contain a definition for 'NonExistentFdMagicApi'` | `8eb188e3c5ac` |

### Framework Defect Caught & Fixed During Proof
- **Stryker.NET root solution auto-discovery:** Running `dotnet-stryker` from the repo root auto-discovered `FoundationDesigner.sln` and attempted to run `FoundationDesigner.Tests.csproj` (which has no `Gate=G3` trait) instead of `OptiStruct.AutoVerify.Tests.csproj`. Fixed in `verify.ps1` by running Stryker from `tests\OptiStruct.AutoVerify.Tests` with `"test-projects": ["OptiStruct.AutoVerify.Tests.csproj"]`, yielding the verified `31.58% < 65%` mutation rejection on `FD-F5B`.
