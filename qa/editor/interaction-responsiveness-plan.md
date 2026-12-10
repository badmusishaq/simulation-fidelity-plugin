# Interaction coverage audit and responsiveness proposal

10 December 2026. Responsiveness proposal only: the new timing pipeline below is not implemented.

## The 56 unresolved routes

The completed Editor/player captures contained 56 distinct unresolved route IDs, not 56 proven missing gameplay behaviours:

| Origin | Previous routes | Finding |
|---|---:|---|
| EventSystem | 36 | 35 bindings represented ten configured UI actions. One additional mouse read came from parsing framework implementation source. |
| Player fallback | 14 | Source reads from an attached disabled legacy component duplicated active modular input/effect discovery. |
| Input provider | 6 | Command, sprint, secondary fire and three legacy joystick movement/jump alternatives have no supported effect mapping in the current adapter output. |

After generation through XFAM, these become 16 unresolved logical routes: Cancel, Click, MiddleClick, Navigate, Point, RightClick, ScrollWheel, Submit, TrackedDeviceOrientation, TrackedDevicePosition; commandPressed, horizontal, jumpPressed, secondaryShootPressed, sprintHeld, vertical. There are 44 unresolved binding observations: 35 UI and nine provider bindings. Nine supported effect routes remain represented by 13 bindings. With five movement routes, the expected capture denominator is 30 logical routes.

The joystick alternatives remain disclosed as unresolved mappings; they are not six newly proven broken behaviours, and keyboard evidence must not certify joystick hardware. UI binding discovery also does not establish a working UI outcome. Complete Interaction Fidelity and total XFAM remain pending while required effects lack evidence.

Changes: active/enabled scope for executable source readers; project source rather than framework implementation parsing; comment stripping; unresolved action identity independent of alternative physical control; disabled/inactive input-reader scope diagnostics in the profile Inspector; equal weight per required logical route instead of per measured binding. Out-of-scope components are not awarded passes. Re-run discovery when their activation/configuration changes. Dynamic activation discovery remains a limitation.

Verification: 173/173 Unity 2022.3 Edit Mode regression tests passed (`interaction-route-results.xml`), including disabled readers, distinct objects/actions, alternative binding identity and equal logical-route weighting. Live SampleScene generation through XFAM produced the counts above and the disabled PlayerController diagnostic. All 52 scene/gameplay source files match the pre-task hash snapshot. Fresh tester-led Editor and Windows player captures remain pending; earlier 70-route packets retain their historical requirements and must not be relabelled as new captures.

## Current timing limitations

### Fresh Editor capture

Finished through XFAM after the tester completed the route; saved capture timestamp `2026-12-10T20:28:57Z` (22:28:57 Africa/Kigali). All 14 supported interaction routes passed at individual route score 1.0: five movement/jump routes and nine effect routes. Coverage is 14/30, with 16 unresolved logical routes represented by 44 unsupported binding observations. Full Interaction Fidelity and total XFAM remain pending, not 100. Existing frame-sampled movement onset observations were 21–30 ms; effect hook intervals were 0.2–2.4 ms and must not be treated as complete physical input latency.

Procedural Fidelity is 65.58/100: configuration 29/32, connectivity 100%, automated execution 7/30, six supported untested and 17 unsupported, zero order violations/timeouts/runtime errors. The four configured Room 1 door checks passed, including the locked re-approach with 2.00 seconds observed. A separate discovered Robot approach remains untested; the human player's approach does not verify that actor. Visual/performance companion measurements are reused historical evidence, not fresh measurements from this interaction capture. XFAM's Windows build-and-test action was started for the matching player capture; its gameplay verdicts are pending.

### Completed Windows player comparison

XFAM built/launched token `1089831375564a77b9be6234704837e6`. After tester completion and F8, automatic import was verified without using manual import: Unity displayed “Desktop gameplay report imported”, and both original and Library PlayerCaptures packet have SHA256 `40D637BCC971DD2812F063F2EAEF57B89A9B58C2779EB0025F216CDFE851C3D8`. The required interaction route set and procedure definition match the Editor capture exactly.

| Result | Editor | Windows player |
|---|---:|---:|
| Required interaction routes measured | 14/30 | 14/30 |
| Passing measured routes | 14 | 13 |
| Failed measured routes | 0 | 1 |
| Supported effect routes passing | 9/9 | 9/9 |
| Unresolved logical routes | 16 | 16 |
| Full Interaction Fidelity | Pending | Pending |
| Procedural Fidelity | 65.58/100 | 65.58/100 |
| Procedural automated coverage | 7/30 | 7/30 |
| Total XFAM | Pending | Pending |

The player forward/W route averaged 0.983478 across 16 isolated attempts and retains Fail because at least one attempt failed; the latest attempt passed (3.321 displacement against 0.250 required, frame-sampled onset 25.1 ms). The saved summary does not expose individual earlier attempt timings, so it cannot identify which earlier threshold failed. This is retained partial evidence, not a claimed gameplay input defect. Other movement/jump routes and all nine effects passed at 1.0. Unexercised alternative bindings remain untested.

Both reports passed the four configured pressure-pad lock/unlock and door-open/locked-re-approach checks. Configuration remains 29/32; connectivity 100%; six supported procedural checks remain untested and 17 candidates unsupported. Both have zero order violations, timeouts and runtime errors. All 52 scene/gameplay source files remain unchanged. The proposed responsiveness pipeline has not been implemented.

Movement and supported effects already use a response budget (default 250 ms) in their score. Movement polls frames; effects timestamp observed input during Update and the subsequent observable change/method hand-off. These are engine observation estimates. A sub-millisecond method interval must not be interpreted as physical button-to-screen latency. Release, hold semantics, continuous analog tracking and general object-contact responsiveness do not yet share a complete timing model.

## Proposed shared response episode

Record one attributable stimulus-to-effect episode with stable action, device/control, actor/target, capture attempt, source evidence and clock/phase provenance. Capture:

1. Input event timestamp, action delivery timestamp and input phase. Use Input System event/context timestamps rather than callback arrival as the start. Copy values during callbacks; do not retain CallbackContext. Legacy Input receives an interval bounded by consecutive polls, not invented precise event timing.
2. Eligibility time and discovered/configured intentional delay: hold duration, cooldown, dwell or prerequisite. Report raw elapsed delay and delay after eligibility separately. Do not silently subtract arbitrary delays or learn a slow implementation as acceptable.
3. Expected effect onset, correctness, completion and timeout. Use existing reusable outcome adapters and compiled observation hooks. Never invoke gameplay methods to manufacture a response.
4. Frame, fixed tick, update phase, time scale, focus, target device and timing uncertainty. Verify clock alignment on each runtime/session and across capture attempts.

| Interaction | Response to observe |
|---|---|
| Press | Correct state/movement/action onset after the press |
| Release | Stop/cancel or release-triggered effect, respecting configured inertia/deceleration |
| Hold | Initial feedback, configured hold completion and sustained response as separate expectations |
| Mouse, stick, touch, XR | Direction/threshold onset plus continuous tracking lag/error where a supported mapping exists; dead zones and hysteresis are explicit |
| 2D/3D contacts | Qualified enter/stay/exit callback for the exact object pair to its expected state/event hand-off |
| UI | Dispatch/action to handler and expected observable UI state |

Collision timestamps begin at the engine-observed contact callback, not an unknowable earlier physical touch. Continuous-control correlation must reject unrelated motion and ambiguous simultaneous inputs. Unsupported or ambiguous mappings remain untested, with reasons. No universal automatic inference can guarantee the designer's intended behaviour in arbitrary code.

## Scoring proposal

Keep correctness and responsiveness visible separately. For each valid, attributable attempt, correctness C is zero for a wrong/missing required response; a response factor L is one within an explicit good-delay budget G, decreases toward zero at a reject/deadline R, and is zero beyond R. Candidate formula: L = clamp((R - delay)/(R - G), 0, 1), with R > G. Attempt score = C * L. This is a proposed policy, not a scientifically established universal fidelity formula.

Aggregate attempts within logical routes before combining routes. Preserve failures, deadlines, coverage and binding/device evidence. Report sample count, median, p95, deadline compliance and jitter; only report high percentiles when the sample count supports them. Uncertainty overlapping a threshold produces a bounded/inconclusive timing result instead of false precision. Coverage must prevent unobserved required routes from receiving a complete score.

Budgets need editable interaction/experience requirements, with clearly labelled provisional presets and their provenance. Target FPS gives useful frame-equivalent context, not permission to relax an intended response requirement automatically. The existing blanket 250 ms default should not be presented as a research-validated universal limit. Correctness remains mandatory; responsiveness is the central quality measure once the effect is attributable. Final aggregation weights should be explicit and validated before release.

## Implementation order and verification

1. Shared episode schema, clock/uncertainty model and timestamp acquisition; migrate existing timing labels without rewriting historical evidence.
2. Press/release/hold and mouse/controller/touch/XR adapters using discovered bindings and configured action interactions.
3. Qualified 2D/3D contact and UI hand-off timing, reusing procedure observations without awarding a second correctness credit for the same evidence.
4. Editable budgets, score policy, response distributions and consistent Editor/player reports.

Regression fixtures must cover known one/multiple frame delays, fixed-step delays, intentional holds, release/inertia, unrelated actors, wrong outcomes, timeouts, overlapping controls, dead zones, low FPS, focus loss, pause, respawn and unsupported/custom devices. Identical evidence must score identically in Editor/player; live timing may legitimately differ. Measure observer overhead and label instrumented Development Player results. Physical button-to-photon, displayed pixels, audio or haptic output latency requires external validation or appropriate hardware instrumentation; in-engine capture cannot prove it alone.

## Primary references

- [Unity Input System event queue](https://docs.unity.cn/Packages/com.unity.inputsystem@1.14/manual/timing-input-events-queue.html): events are batched at update boundaries; event time differs from callback arrival.
- [Unity CallbackContext](https://docs.unity.cn/Packages/com.unity.inputsystem@1.14/api/UnityEngine.InputSystem.InputAction.CallbackContext.html): timestamp, control and action phase evidence, with callback-scoped lifetime.
- [Unity Input System interactions](https://docs.unity.cn/Packages/com.unity.inputsystem@1.14/manual/Interactions.html): press/hold/tap semantics and intentional interaction durations.
- [Unity time and frame management](https://docs.unity3d.com/6000.0/Documentation/Manual/TimeFrameManagement.html): variable frame updates and fixed simulation steps require separate phase evidence.
