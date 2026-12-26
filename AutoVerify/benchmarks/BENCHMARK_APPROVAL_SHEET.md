# Foundation Designer Engineering Benchmark Approval Sheet (Trust Rule #3)

> **Status: `APPROVED` — Signed off by `mdvaleed7` on `2026-12-26T08:27:52Z`**  
> All 6 engineering benchmarks below have been reviewed and approved by the repository owner in [`foundation_designer_benchmarks.json`](foundation_designer_benchmarks.json) and sealed into `AutoVerify/protected_manifest.json`. Any future modification to expected values, clauses, units, or tolerances requires human review and re-sealing (`G1` + `CODEOWNERS`).

| ID | Standard & Edition | Clause | Metric & Units | Independent Hand Calculation | Expected Value | Tolerance | Approval Status |
|---|---|---|---|---|---:|---:|---|
| `BM-FD-01` | IS 1904:1986 | Concentric rigid base equilibrium | `bearing_q_max_kpa` (`kPa`) | $A=6.25$, $W_{\text{ob}}=201.5625$, $(950+201.5625)/6.25$ | `184.25` | `±0.01` | `APPROVED` (`mdvaleed7`, 2026-12-26) |
| `BM-FD-02` | IS 1904:1986 | Biaxial shear-moment envelope `q_max` | `bearing_q_max_kpa` (`kPa`) | $q_0=176.25$, $M_x=105$, $M_y=140$, $Z=2.60417$, $176.25+94.08$ | `270.33` | `±0.01` | `APPROVED` (`mdvaleed7`, 2026-12-26) |
| `BM-FD-03` | IS 1904:1986 | Biaxial shear-moment envelope `q_min` | `bearing_q_min_kpa` (`kPa`) | $176.25-94.08$ | `82.17` | `±0.01` | `APPROVED` (`mdvaleed7`, 2026-12-26) |
| `BM-FD-04` | IS 456:2000 | Cl. 34.2.3.1 cantilever moment | `is456_cantilever_mu_knm` (`kN·m`) | $c=1.025$, $384 \times 2.5 \times 1.025^2 / 2$ | `504.30` | `±0.01` | `APPROVED` (`mdvaleed7`, 2026-12-26) |
| `BM-FD-05` | IS 456:2000 | Annex G flexure (`M25`, `Fe500`) | `is456_required_ast_mm2` (`mm²`) | $M_u=504.3$, $b=2500$, $d=492$, $\text{rad}=0.846667$ | `2455.54` | `±1.0` | `APPROVED` (`mdvaleed7`, 2026-12-26) |
| `BM-FD-06` | IS 456:2000 | Annex G flexure (`M30`, `Fe415`) | `is456_required_ast_mm2` (`mm²`) | $M_u=716.1458$, $b=2600$, $d=542$, $\text{rad}=0.856231$ | `3803.45` | `±1.0` | `APPROVED` (`mdvaleed7`, 2026-12-26) |
