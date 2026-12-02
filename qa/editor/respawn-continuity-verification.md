# Capture continuity across respawns

Verified 2 December 2026 in Unity 2022.3.6f1, Awesome Platformer / Gameplay, through the XFAM window. No gameplay scene edits or project scripts were added.

## Live result

Capture displayed local timestamp **12/2/2026 9:48:49 PM**. XFAM survived an automatic Gameplay scene reload and continued recording a fresh attempt. The earlier run in which the tester used Unity Play/Stop is not evidence of in-game continuity.

| Measurement | Result |
| --- | --- |
| Attempt 1 | 0.00–10.38 s; ended at scene-unloaded/respawn boundary; 1/4 outcomes verified; Procedural 70/100 |
| Attempt 2 | 10.42–125.77 s; ended through Finish gameplay capture; 2/4 verified; Procedural 80/100 |
| Coin collection | Attempt 1 untested; attempt 2 pass, ScoreScript.scoreCount 0 → 1 |
| Damage | Pass in both attempts; attempt 2 PlayerDamage.lifeScoreCount 3 → 2 |
| Configuration | 8/8, 100% |
| Prerequisite validation | 100%; no prerequisites inferred here, so this is not proof of full gameplay connectivity |
| Session execution coverage | 2/4 configured definitions, 50% |
| Order violations / timeouts / runtime errors | 0 / 0 / 0 |
| Session Procedural Fidelity | 80/100 |
| Total XFAM shown in Unity | 95/100 |

Frog jump and boss health remain diagnostic/untested, earning no execution credit. Coverage refers to the four configured definitions, not every possible gameplay procedure. The other dimensions were refreshed through Run project profile earlier in this verification session: Visual 100, Interaction 100, Performance 100. Weights are 15/35/25/25; total = 15 + 35 + 20 + 25 = 95.

## Reusable behavior

Tester-led capture keeps its observer alive across scene reloads and rebinds the configured scene. Each attempt gets fresh state baselines, prerequisite state and deadlines. It does not borrow a prerequisite pass from another attempt. Session coverage accumulates independent verified outcomes, but a later pass cannot erase an earlier failed attempt. Configuration retains the worst finding across attempts.

An in-place respawn that does not unload the scene can be separated using **Mark new procedure attempt**. That button marks a boundary; it does not supply an outcome verdict. Automatic detection of arbitrary in-place respawn semantics is not claimed. Other scenes are not silently evaluated against the configured scene's definitions. Unity Stop ends capture.

The combined timeline labels each entry by attempt, joins same-frame method entry/normal-return pairs, and coalesces consecutive identical observations into time/frame spans. Different state transitions and attempt boundaries stay separate. The live report showed a merged damage method pair at 4.36 s / frame 2672 with two observations. The session contained 2,856 underlying event observations, not 2,856 distinct gameplay procedures.

## Regression verification

**36/36 Unity tests passed**, including an isolated real scene reload with a persistent observer and fresh second attempt. Regressions also verify cross-attempt coverage, prerequisite isolation, retaining earlier failures, timeline consolidation, and existing method/contact/scoring behavior. Results: procedural-evaluator-results.xml.

The reload integration fixture lives in qa/fixtures~/method-observation and belongs only in an isolated test project. It is never installed into Awesome Platformer.
