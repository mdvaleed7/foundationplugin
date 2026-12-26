# OptiStruct-AutoVerify — Foundation Designer Verification Program

Hardened Karpathy `autoresearch` loop (Trust Rules 1–6 + Additional Non-Negotiable Trust Controls 1–9) for `mdvaleed7/foundationplugin`.

## Trust Rules & Controls Summary
1. **Isolated Evaluator:** Authoritative verdicts run strictly through `OptiStruct-TrustedEvaluator-Foundation\run-trusted-evaluator.ps1` outside the git repository (fail-closed self-hash verification, credential scrubbing, out-of-workspace evidence store).
2. **Scope & Protected Files (G1):** Edit only `AutoVerify/experiment.json` `allowed_paths`. Never modify protected tests, benchmarks, tolerances, `test_inventory.json`, `packages.lock.json`, analyzer configs, evaluator scripts, CI, or `CODEOWNERS`.
3. **Reproducible Environment (G1/G2):** Locked NuGet restore (`packages.lock.json`), Roslyn + `SonarAnalyzer.CSharp 9.32.0.97167` (LGPL-3.0 build-time only), zero new warnings, `environment_manifest.json` per run.
4. **Test Integrity & Human Benchmarks (G3/G4):** Discovered (`--list-tests`) + executed (TRX) FQN verification against `test_inventory.json` + 189 existing `FoundationDesigner.Tests` regression checks. Draft benchmarks (`DRAFT`) and quarantined mandatory tests ALWAYS return `BLOCKED`, never `PASS`.
5. **Coverage & Mutation (G5):** Coverlet + Stryker.NET 4.8.1 exact Roslyn UTF-16 `TextSpan` diff mutation on changed files in `FoundationDesigner.Core/Calculations/`.
6. **Real Desktop WPF GUI (G6):** FlaUI.UIA3 invokes real buttons on `FoundationDesigner.UI.exe` (`ChkGrossSbcConfirmed`, `BtnRunFullCheck`, `BtnAutoSize`) and asserts functional status transitions + responsiveness latency.
7. **Live CSI Safety (G7):** Live ETABS 24 / SAFE 22 verification operates exclusively on disposable copies / verified read-only snapshots (unrun = `BLOCKED`, never `PASS`).
8. **Candidate Only (Control 9):** Every verdict stamps `CANDIDATE_ONLY_NOT_QUALIFIED_FOR_PRODUCTION_RELEASE`. Never merge to `main`.
9. **Stop Conditions:** Stop on budget exhaustion (`10 experiments / 2 hours`), 5 consecutive rejections, protected-file edit, dependency change, quarantine, or engineering approval needed.
