# Guarded contact and coroutine/animation hand-off verification

Unity 2022.3.6f1, Awesome Platformer / Gameplay. Verification is performed through XFAM, with tester-led gameplay and no scene edits or project scripts.

## Supported evidence

- Boolean-guarded OnTriggerEnter2D callbacks: XFAM observes the actual contact argument and guard at method entry, before gameplay can change the guard. A rejected tag or blocked guard remains untested, rather than passing or failing an inapplicable outcome.
- Resumed coroutine steps: Editor-only IL hooks observe the integer write after a supported WaitForSeconds yield. Creating the iterator or reaching its initial yield does not count as completing the step.
- Animation hand-off: the generated check requires an integer transition, the expected Animator state, the authored animation-event method after that state was observed, and the resulting Animator state. An earlier callback cannot satisfy a later check.
- Conditional terminal outcome: at the authored terminal counter value, the expected animation and disabled receiver component must both be observed. A counter change alone cannot pass that terminal outcome.

Discovery is intentionally bounded to supported source patterns. It does not prove arbitrary C# semantics, coroutine cancellation correctness, every animation branch, or complete game coverage. The frog check covers a jump-to-completion hand-off; it does not independently establish that all three jumps travelled the correct distance or that direction reversal was correct.

## Regression tests

The isolated Unity suite passed **46/46 tests** on 5 December 2026. See guarded-handoff-results.xml. Tests exercise compiled hooks, yield preservation, correct and rejected contact tags, blocked guards, unsupported mutation prefixes, missing animation/terminal outcomes, ordered animation start/callback/final state, and existing evaluator/respawn regressions.

The temporary test project is excluded by /qa/UnityEvaluatorTemp/ in .gitignore. QA fixtures are not installed into Awesome Platformer.

## Live result

Verified through XFAM on **6 December 2026**, Unity 2022.3.6f1 / Direct3D11 / Editor Play Mode. The latest capture displays local timestamp **12/6/2026 10:49:59 AM**, with one 205.66-second attempt and 199 event observations. It was finished using **Finish gameplay capture** in XFAM.

| Automated check | Verdict | Recorded evidence |
| --- | --- | --- |
| Coin collection | Pass | ScoreScript.scoreCount 0 → 1 following Coin-tagged contact |
| Player damage | Pass | PlayerDamage.lifeScoreCount 3 → 2 following DealDamage |
| Frog jump / animation hand-off | Pass | jumpedTimes 0 → 1; expected jump animation started: True; completion callback: True; completion animation: True |
| Boss guarded contact / terminal hand-off | Pass | Bullet-tagged OnTriggerEnter2D with canDamage guard; health 1 → 0; terminal hand-off required: True, verified: True; requires BossDead and disabled BossScript |

| Session measurement | Value |
| --- | --- |
| Configuration | 8/8, 100% |
| Prerequisite validation | 100%; no explicit prerequisite chain is inferred across these four checks |
| Execution coverage | 4/4 configured definitions, 100% |
| Procedural Fidelity | 100/100 |
| Order violations / timeouts / runtime errors | 0 / 0 / 0 |
| Total XFAM displayed in Unity | 100/100 |

The project profile was refreshed through XFAM immediately before tester-led capture (report timestamp 10:47:12 AM): Visual 100, Interaction 100, Performance 100. Weights: 15/35/25/25. Procedure contributes 25/25 points to the total.

The tester restarted capture several times. XFAM's comparison retained an earlier separate session (10:49:09 AM) with 3/4 coverage, Procedural 90/100 and total XFAM 97.50/100. The latest 4/4 verdicts were inspected in their own attempt; they were not inferred by combining different Editor sessions.

The Gameplay scene was already dirty before verification. It was neither edited nor saved by this verification. SHA-256 hashes of the on-disk Gameplay scene, FrogScript.cs, BossHealth.cs and BossScript.cs matched before and after. No project scripts were added. Existing visual references were not recaptured or approved.

This demonstrates the supported jump-completion and lethal-hit hand-offs in this project. It does not establish all frog directions, movement distances, repeated cycles, boss invulnerability branches or all possible procedures. Those require additional supported definitions and exercised branches.
