# OptiStruct Foundation Designer — development preview

This is source-only engineering development code, not a qualified professional-design release or construction software. Existing preliminary isolated footing workflows and demo ETABS provider are retained. The independent raft/soil and SAFE handoff workflows are under qualification, and native generation is restricted to guarded QA/test models. No production write or automatic construction approval is authorized by this preview.

## Scope and limits

- Preliminary footing and independent pressure checks require reviewed load signs, units, typed service/ultimate cases, gross geotechnical allowable pressure and full-contact assumptions. Net bearing pressure is not implemented.
- Reusable mesh-preview code and signed finite one-way-shear demand recovery were verified on manufactured and specific synthetic SAFE raft witnesses. This does not establish general raft shear capacity. Actual synthetic X shear demand converged between the two refined meshes; bending My did not (7.36% difference, above the 2% criterion). Do not publish a design pass from these results.
- Independent manufactured shell reference-offset wrench recovery matched expected six-action loads, but alternative signed shell-resultant line integration returned approximately -6.03 kNm versus the independent -12 kNm torsion oracle. That method is experimental and must not replace nodal equilibrium.
- Exact finite Y-side moment recovery, common non-tensor contour meshing and corner ownership are NOT CHECKED on the actual model; the standalone synthetic transition-mesh certifier is QA only.
- Punching, effective depth, reinforcement/anchorage, crack width, settlement acceptance, and actual project capacity remain NOT CHECKED. Do not use design outputs for construction. Each project requires competent independent review.

## Build and tests

Use the .NET 8 SDK to build the solution and run offline automated tests:

    dotnet build FoundationDesigner.sln -c Release
    dotnet test FoundationDesigner.Tests/FoundationDesigner.Tests.csproj -c Release

Separate .NET 10 Windows companion tools require the user's legitimately installed CSI SDK assemblies (ETABS 24 / SAFE 22). Vendor binaries and installers are not distributed. Do not use companion tools on production models; native runtime qualification remains limited.

Self-contained Python offline experimental diagnostics (standard library only):

    python docs/engineering/qa-wrench-offline/Certify-TransitionMeshQa.py
    python docs/engineering/qa-wrench-offline/Integrate-SignedShellResultantQa.py

The second diagnostic is a fail-closed comparison, not a qualified demand solver. Its native input files are not distributed. Existing repository documentation may describe earlier development stages; this status governs this source preview.

No open-source license is asserted by this README.
