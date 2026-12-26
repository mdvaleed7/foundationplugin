# `foundationplugin` — Permanent Engineering & Development Standards

Read [`PROJECT_CONTEXT.md`](docs/engineering/PROJECT_CONTEXT.md), [`ENGINEERING_DECISIONS.md`](docs/engineering/ENGINEERING_DECISIONS.md), [`VALIDATION.md`](docs/engineering/VALIDATION.md), [`VERIFICATION_MATRIX.md`](docs/engineering/VERIFICATION_MATRIX.md), and [`ROADMAP.md`](docs/engineering/ROADMAP.md) before editing.

## 1. Repository Role & Solution Architecture
- **Role:** Standalone .NET 8 WPF desktop application and C# library for RCC isolated and combined footing sizing, cost optimization, IS 456:2000 & IS 1904:1986 verification, 1D Euler-Bernoulli Winkler strip FEA, DXF plan generation (`netDxf`), and QuestPDF calculation reports.
- **Strict Layer Separation (`FoundationDesigner.sln`):**
  - `FoundationDesigner.Core` (`net8.0`) — Pure engineering math, models, sizing, optimization, `FootingDesignEvaluator`, and `FEEngine` (ZERO UI or COM references).
  - `FoundationDesigner.ETABS` (`net8.0`) — Reaction import adapter (currently offline demo provider; `IsDemoData == true`).
  - `FoundationDesigner.Drawing` (`net8.0`) — AutoCAD DXF plan generator (`netDxf`).
  - `FoundationDesigner.Reporting` (`net8.0`) — Transparent QuestPDF calculation report generator.
  - `FoundationDesigner.UI` (`net8.0-windows`) — **WPF-UI (`lepoco/wpfui` 4.3.0) Fluent Design** MVVM desktop workspace (`CommunityToolkit.Mvvm`, Light/Dark theme, `FluentWindow`).
  - `FoundationDesigner.Tests` (`net8.0`) — xUnit verification suite covering Core, ETABS mock, Drawing readback, and Reporting PDF output.

## 2. Governing Design Codes, Sign Conventions & Units
- **Standards:** IS 456:2000 (LSM — Cl. 26.5.2.1, Cl. 31.6.3.1, Cl. 34, Table 19, Table 20, Annex G) & IS 1904:1986 (bearing, sliding FOS ≥ 1.5, overturning FOS ≥ 1.5).
- **SI Core Boundary Units:** Lengths in `m`, forces in `kN`, moments in `kN·m`, pressures in `kPa` (`kN/m²`), densities in `kN/m³`, concrete/steel strengths `fck`/`fy` in `MPa`, rebar areas `Ast` in `mm²`.
- **Signed Reaction Invariant:** `Reaction.Fz > 0` denotes downward compression; `Fz <= 0` denotes zero load or uplift. **NEVER** apply `Math.Abs(Fz)` to qualify an upward/uplift load for automatic compression-only sizing or optimization.
- **Unimplemented Features Must Fail Explicitly:** `FEEngine.SolvePlateOnElasticFoundation` MUST throw `NotSupportedException` until a genuine verified 2D Kirchhoff/Mindlin plate mesh solver is implemented. Never return silent dummy or point-spring approximations.

## 3. Data Provenance & Report Honesty Rules
- **Mock vs Live Data:** Keep `EtabsService.IsDemoData` and `DataOrigin` prominently surfaced in the WPF banner and PDF footer. Never present mock/demo reactions as live ETABS imports.
- **Transparent Reporting:** `ReportGenerator` MUST report actual `FootingEvaluationResult` outcomes distinguishing `PASS`, `FAIL`, `NOT APPLICABLE`, and `NOT CHECKED`, with demand, capacity, utilization ratios, warnings, scope limitations, and UTC timestamp. Never hardcode `"found to be safe"`.
- **DXF Coordinate Origin:** Always translate columns relative to the footing/cluster centroid `(cx, cy)` when plotting onto the local `(0,0)`-centered footing outline.

## 4. Mandatory Build & Test Verification
```powershell
dotnet build FoundationDesigner.sln -c Release
dotnet test FoundationDesigner.Tests/FoundationDesigner.Tests.csproj -c Release --no-build --verbosity normal
```
- **Gate:** `0 warnings`, `0 errors`, `100% tests passing`. Never claim live ETABS reaction import or interactive WPF visual sign-off unless actually executed.

## 5. Git, OptiStruct-AutoVerify & Release Governance
- Follow [`AutoVerify/program.md`](AutoVerify/program.md) and [`AutoVerify/RELEASE_QUALIFICATION_GATE.md`](AutoVerify/RELEASE_QUALIFICATION_GATE.md) for all autonomous experiments (Trust Rules 1–6 & Additional Non-Negotiable Trust Controls 1–9).
- Edit ONLY paths declared in `AutoVerify/experiment.json` (`allowed_paths`); never edit protected tests, benchmarks, `test_inventory.json`, `packages.lock.json`, analyzer configs, `AutoVerify/verify.ps1`, `.github/*`, or merge directly to `main`.
- Authoritative verdicts are produced exclusively by the out-of-workspace Trusted Evaluator (`OptiStruct-TrustedEvaluator-Foundation\run-trusted-evaluator.ps1`) and stamped `CANDIDATE_ONLY_NOT_QUALIFIED_FOR_PRODUCTION_RELEASE`. Unapproved (`DRAFT`) benchmarks or unrun checks ALWAYS report `BLOCKED`, never `PASS`.
