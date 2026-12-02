# Shared procedural evaluator regression tests

Latest verification: 2 December 2026 in Unity 2022.3.6f1. All 36 cases passed (31 package cases and 5 integration fixture cases). See respawn-continuity-verification.md for the latest live result, attempt isolation and timeline consolidation; method-observation-verification.md describes method fixture setup. The 29 November 2D capture below is retained as historical evidence.

The procedural tests invoke the same evaluator and UnityEvent subscriptions used by capture, in temporary preview scenes. No gameplay scene, profile or project asset is modified.

| Case | Verified result |
| --- | --- |
| Correct prerequisite order | Both outcomes pass; procedural score 100%. |
| Dependent event before prerequisite | Dependent outcome fails; one order violation. |
| Unreviewed field-only observation | Remains untested; no procedural execution score. |
| Triggered outcome not reached by deadline | Fails; one timeout. The test uses a zero-second deadline to avoid timing-dependent sleeps. |
| Only one of two branches exercised | One pass, one untested; execution coverage 1/2 and procedural score 80%, with configuration and connectivity passing. |

## Run again

1. Install the package into a Unity project with Unity Test Framework installed.
2. Add `"testables": ["com.simulationfidelity.prototype"]` at the top level of the project's `Packages/manifest.json` (alongside `dependencies`).
3. Open **Window > General > Test Runner**, choose **EditMode**, and run **SimulationFidelity.Tests.GameplayProcedureEvaluatorTests**. Run all tests to include the visual scoring regressions.
4. For automation, close that test project in the Editor and invoke Unity with `-batchmode -nographics -projectPath <project> -runTests -testPlatform EditMode -testResults <results.xml> -logFile <log.txt>`. Do not add `-quit`, which can interrupt the test runner.

These are evaluator integration regressions, not a claim that arbitrary project procedures can already be discovered and verified automatically. Gameplay discovery, physical approach timing, and tester-led end-to-end capture still require separate project-level verification.

The NUnit result artifact is `procedural-evaluator-results.xml`.

## 2D trigger adapter and live verification

The original gap was between source discovery and runtime evidence: discovery could list 2D callbacks, but runtime capture only subscribed to serialized UnityEvents. Field-only diagnostics were also absent from the event timeline.

The package now generates a supported contact definition for a flat, single-tag-guarded `OnTriggerEnter2D(Collider2D)` body containing an integer increment/decrement. The tag may be a literal or a resolvable authored static string literal/constant. Discovery does not run project static initializers. An ephemeral XFAM component observes the matching physics contact and the shared evaluator independently verifies the field transition within the configured deadline. The component is removed when capture ends and is never saved to the scene. The timeline identifies these entries as 2D trigger contacts; diagnostic field observations are separately labelled and earn no execution credit.

Generate Profile now saves generated procedure definitions too. Refresh discovery uses the same merging logic and upgrades old unreviewed field-only candidates when a supported contact adapter exists. Existing reviewed/custom definitions are retained. Package-internal UI counters are excluded from generated gameplay definitions.

Additional regressions cover a contact with and without its expected field change, wrong-tag rejection, observer cleanup, supported simple guard parsing, unsupported unconditional/nested parsing, and diagnostic timeline entries. Contact tests invoke the observer delegate; real Unity physics delivery was separately verified in the live capture below.

Live Awesome Platformer / Gameplay verification, Unity 2022.3.6f1, 29 November 2026:

- Generated through XFAM in Edit Mode. No scene edits or project scripts were added.
- Tester collected seven coins. XFAM recorded seven physics contact events (the first at 8.34 s / frame 5115).
- Coin check: **Pass**, expected `Player / ScoreScript.scoreCount` to increase after contact with tag Coin.
- Remaining three definitions (player life counter, frog jump counter, boss health counter): **Untested**. Their execution patterns have no supported independent trigger adapter yet.
- Configuration: **8/8, 100%**. Prerequisite graph validation: **100%**; no prerequisites were inferred for these checks, so this does not establish gameplay branch connectivity.
- Execution coverage: **1/4 configured definitions, 25%**. One supported contact outcome is verified; three diagnostic candidates remain untested. This is not coverage of every procedure in the project.
- Procedural Fidelity: **70.00/100** = 40% configuration + 20% prerequisite validation + 40% × 25% execution.
- Order violations / timeouts / runtime errors: **0 / 0 / 0**.
- Total XFAM displayed in Unity: **92.50/100**, combining this capture's procedure score with the existing project-profile visual, interaction and performance scores of 100. Weights: 15%, 35%, 25%, 25%. Those other dimensions were not freshly captured during tester-led procedure capture.

Scope remains deliberately limited: arbitrary C# calls, complex control flow, inherited callback analysis, dynamically computed tag expressions, spawned receivers and cross-scene procedure continuity need additional adapters/verification. A supported contact plus a field transition is correlated evidence for that generated expectation, not a proof that arbitrary gameplay semantics are correct. Untested observations must not be represented as passing execution.
