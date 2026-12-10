# Shared responsiveness implementation

10 December 2026. Package implementation; no scene or project gameplay script changes.

## Shared model

`InteractionTimingEvidence` is serialized with each input observation in both Editor captures and development player packets. It records phase, input/effect timing provenance, bounded response delay, full-credit budget, reject deadline, intentional hold duration, correctness, timing credit, resulting score, frame and verdict. Each binding retains up to 128 recent episodes; observers retain their scored-attempt aggregates beyond that limit. Historical packets without this evidence keep their original stored row scores.

`InteractionInputClock` passively subscribes to Input System state/delta events and preserves discrete button press/release timestamps with press/release hysteresis. Missing event timestamps, unsupported controls, hot-plugged devices and legacy observation use explicitly labelled polling intervals. No actions are enabled, virtual devices injected or gameplay methods invoked. The measurement ends at an engine-observed response; it is not physical input-to-display latency.

For a valid attributable response, timing credit is `clamp((R - delay)/(R - G), 0, 1)`, where G is the editable full-credit budget and R is the larger reject deadline. Attempt score is correctness multiplied by timing credit. Provisional defaults: G = 250 ms, R = 1,000 ms. Correct responses at 50/250 ms receive 1.0 credit, at 625 ms 0.5, and at/after 1,000 ms zero. These are explicit prototype requirements, not universal research-validated recommendations. Invalid budgets or uncertainty crossing the full-credit threshold remain inconclusive. Failure evidence is retained across later passes.

Timing intervals use the earliest/latest input and observable-effect bounds. Discrete button events can narrow the input bound to one timestamp; frame-observed movement remains bounded by consecutive observations. The conservative interval end determines credit when the verdict is unambiguous.

## Press, release and hold

- Press measures input to the first observable movement/effect, with the configured movement threshold or exact effect still required for correctness.
- Release measures input release to movement settling below an editable speed threshold, confirmed over 50 ms. It requires preceding attributable movement and cancels attribution when competing inputs occur.
- Hold measures continuing directional movement after an editable intentional held duration (default 0.25 s). That duration is excluded from response delay. Early release remains unexercised, not a failure. This first adapter checks the continuing response at eligibility, not the fidelity of an entire arbitrary charged-attack or continuous analog trajectory.
- Discovery generates separate release/hold checks for supported continuous movement targets whose active local source contains movement/velocity writes. Jump/vertical impulses are excluded. Generated requirements remain editable and must not be interpreted as proof of designer intent or automatic inference of every cooldown/inertia rule.
- Source key/button-up reads generate release-phase effect definitions. Configured effect hold phases only accept changes after eligibility; method hooks before eligibility cannot certify the hold response.

Each required phase has a separate coverage identity. Required unmeasured phases prevent a complete Interaction Fidelity score. Phases share their logical action's weight; additional phases or alternate bindings do not multiply an action's influence. Reports expose per-observation correctness × timing contribution and a clearly labelled measured-subset mean while complete coverage is pending. Automated replay cannot award a press verdict to a release/hold check.

## Verification

188/188 Unity 2022.3 Edit Mode regression tests passed. They cover score degradation, uncertain boundaries, invalid budgets, event timestamp preservation, press/release between polls, early-release holds, observed stopping/continuing motion, transport parity, bounded evidence, phase identities and equal action weighting. Through XFAM's Generate profile in Edit Mode, live SampleScene generated eight release and eight hold binding checks (four logical movement directions, each with keyboard alternatives). Jump remains press-only. The expected denominator expands from 30 to 38 required phase/effect routes; this is explicit additional coverage rather than eight new gameplay actions.

All 52 scene/gameplay source files match the pre-task hash snapshot. Live Editor/player captures must be completed before claiming their new timings or phase verdicts; they remain pending.

## Completed Editor capture

The tester completed the route and XFAM's Finish gameplay capture saved timestamp `2026-12-10T21:04:39Z` (23:04:39 Africa/Kigali). Coverage is 22/38 required phase/effect routes: 18 passing and four retaining failures. Sixteen unresolved logical routes remain explicit, represented by 44 unsupported binding observations. The full Interaction Fidelity and total XFAM remain pending.

Movement phase episode evidence:

| Phase | Episodes | Observed upper-bound range | Episode verdicts |
|---|---:|---:|---|
| Press onset | 34 | 1.5–34.9 ms | 33 pass; one insufficient-distance failure |
| Release to settled movement | 32 | 1.3–337.8 ms | 15 pass; 16 late; one timing interval crossing the pass boundary |
| Hold eligibility to continuing movement | 22 | 0.2–27.5 ms | 22 pass |

These ranges describe the upper ends of engine-observed timing intervals, not exact physical input latency. Hold excludes the configured 250 ms intentional duration. Release uses the profile's 0.02 scene-units/second threshold and 50 ms confirmation; it measures settling rather than the beginning of deceleration. Inertia/smoothing may contribute to settling, so this evidence alone does not prove a gameplay defect or that 250 ms is the correct product requirement.

All four logical hold checks and all nine supported effect routes passed. Right/forward/backward release routes retain late-attempt failures; right press retains one movement-distance failure (0.096 versus 0.250 required) despite prompt onset. One release interval was 245.25–274.86 ms and correctly remains inconclusive rather than receiving a pass. A 317.94–324.15 ms release receives approximately 90.11% timing credit with correctness 100%.

The shared scorer reports a measured-subset mean of 99.15917/100, excluding unmeasured routes. Recomputing the same action/phase/binding aggregation with timing credit held at 1 gives a correctness-only counterfactual of 99.51199/100. Responsiveness therefore reduces this observed subset by 0.35282 points; the remaining loss is movement-distance correctness. This counterfactual explains the timing contribution and is not a complete Interaction Fidelity or XFAM total.

Procedural Fidelity remains 65.58/100, configuration 29/32, connectivity 100%, automated coverage 7/30, six supported untested and 17 unsupported, with zero order violations/timeouts/runtime errors. The matching Windows player was built/launched through XFAM, token `3685e1e4f4e74ca1936b39a22a0b4f9f`; its gameplay timing verdicts are pending tester completion and F8 import.

## Completed Windows player comparison

After the tester completed the route and pressed F8, XFAM automatically imported token `3685e1e4f4e74ca1936b39a22a0b4f9f` (packet timestamp `2026-12-10T21:09:47Z`). Original player packet and Unity Library PlayerCaptures copy are byte-identical, SHA256 `E419262C3522555C0A0DBA8F3ED605E9F801BC4AFFDE3653152DC6D2E4C36D9C`. No manual import was invoked. Required route sets and procedure definitions match exactly between Editor and player.

| Movement timing evidence | Editor | Windows player |
|---|---:|---:|
| Press onset upper-bound range | 1.5–34.9 ms | 0.8–32.8 ms |
| Release-to-settled upper-bound range | 1.3–337.8 ms | 93.4–324.9 ms |
| Hold response after eligibility, upper-bound range | 0.2–27.5 ms | 0.4–15.5 ms |
| Press episodes: pass/fail/inconclusive | 33/1/0 | 24/1/0 |
| Release episodes: pass/fail/inconclusive | 15/16/1 | 10/11/0 |
| Hold episodes: pass/fail/inconclusive | 22/0/0 | 14/0/0 |

The runs have different sample counts and tester trajectories, so these ranges do not establish that either runtime is systematically faster. Hold durations exclude the intentional 250 ms; release includes movement settling under the configured threshold. These remain in-engine measurements, not physical display latency.

| Coverage and score | Editor | Windows player |
|---|---:|---:|
| Measured required phase/effect routes | 22/38 | 22/38 |
| Passing / failed measured routes | 18 / 4 | 18 / 4 |
| Unresolved routes | 16 | 16 |
| Measured-subset mean | 99.15917/100 | 99.38312/100 |
| Correctness-only counterfactual | 99.51199/100 | 99.69566/100 |
| Reduction attributable to timing | 0.35282 points | 0.31254 points |
| Complete Interaction Fidelity | Pending | Pending |
| Procedural Fidelity | 65.58/100 | 65.58/100 |
| Total XFAM | Pending | Pending |

Both runs passed all four logical hold routes and all nine supported effects. Both retain failures on right press (insufficient movement distance) and right/forward/backward release (at least one late stop). Player right press had two scored attempts, with latest displacement 0.186/0.250 and aggregate score 0.87218; it is a distance failure, not a demonstrated late onset. Later passes do not erase earlier failures. All 52 scene/gameplay source files still match the pre-task snapshot.

## Tester route reference

In a clear area, hold W, release and pause, then repeat A, S and D separately. Hold each for approximately one second and leave approximately half a second between keys; overlapping directions intentionally cancel attribution. Jump once, then repeat mouse look, both weapon selections and firing, pickup/drop, keypad and the two pressure-pad branches. Finish the Editor through XFAM; finish the player with F8. No project changes or custom gameplay scripts are needed.
