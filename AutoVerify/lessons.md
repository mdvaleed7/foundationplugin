# OptiStruct-AutoVerify (Foundation Designer) — Experiment Lessons Log

Read this log before proposing any new hypothesis. Record every kept improvement, reverted attempt, flaky test, and root cause concisely.

## Environment & Harness Baseline Findings (2026-12-26)
- **SDK & Tool Pinning:** `.NET SDK 8.0.422`, Windows PowerShell `5.1`, `dotnet-stryker 4.8.1`, `ilspycmd 9.0.0.7889`, `SonarAnalyzer.CSharp 9.32.0.97167` (LGPL-3.0, build-time `PrivateAssets="all"`).
- **Existing Suite Baseline:** `FoundationDesigner.Tests` passes `189/189` tests in ~6s with 0 warnings/errors.
- **Note on `FoundationDesigner.MultiRaft.Safe22`:** Targets `net10.0-windows` (outside the `.NET 8` offline solution; requires `.NET 10` SDK + licensed SAFE 22 runner). `FoundationDesigner.ETABS24` targets `net8.0-windows` x64 and compiles cleanly against local `ETABSv1.dll 2.17.0.0`.
- **WPF-UI 4.3.0 FlaUI.UIA3:** Pure UIA `CheckBox.IsChecked` + `Button.Invoke()` on `MainWindow.xaml` executes deterministically in ~132 ms with zero keyboard-focus dependence.

## Experiment Entries
*(Appended chronologically during autonomous runs; never delete reverted entries.)*
