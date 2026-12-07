# Procedural scoring correction — 8 December 2026

- Configuration uses evaluated pass/fail findings only. Unsupported or untested semantic candidates remain visible and uncovered but do not become configuration failures. Actual component/tag/layer failures remain scored.
- Reset/cancelled approach windows have explicit metadata and separate counts. They do not suppress an applicable verified pass; real failures take precedence, and ordinary unfinished windows still prevent a complete verdict. A capture containing only resets is untested.
- Legacy saved reset evidence is recognized only by its exact recorded reset reason. No missing or unknown evidence is promoted to pass.
- XFAM provides **Recalculate procedural score from saved evidence** under report history. It creates an updated report revision, retains the original as the previous report, and uses recorded attempts only. No scene inspection or gameplay execution occurs during recalculation.
- Archived scoring remains labelled as legacy with its original configuration denominator. New scores carry a procedural scoring version.

## SampleScene verification in Unity 6000.0.29f1

Recalculated the 00:51:37 capture through the XFAM button:

| Measurement | Before | After |
|---|---:|---:|
| Locked re-approach aggregate | Untested | Pass |
| Reset windows retained | 2 | 2 |
| Verified closed observation | 2.02 seconds | 2.02 seconds |
| Automated coverage | 6/30 | 7/30 |
| Untested behaviours | 24/30 | 23/30 |
| Configuration | 29/48 | 29/32 evaluated |
| Untested/review configuration findings excluded | 0 | 16 |
| Procedural Fidelity | 52.17 | 65.58 |
| Total XFAM | 84.57 | 87.93 |

Three actual object failures remain: Pressure Cube (2) has no enabled Collider, (5) has the wrong tag, and (4) is excluded by the required layer mask. Key unlock and keypad-open verdicts remain passing. No new gameplay evidence is claimed.

Unity 2022.3.6f1 regression suite: 139/139 tests passed, covering unsupported configuration, reset plus pass/fail/unfinished evidence, legacy reset migration, reset-only captures, retained real failures and existing continuity/coverage paths. No scene or gameplay script files changed.
