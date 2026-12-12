# Response attribution verification

12 December 2026 · Unity 2022.3.6f1 · isolated `qa/UnityEvaluatorTemp` project.

## Implementation

`InteractionStateEvidence` provides one runtime state gate for Editor replay, player replay and tester-led press capture. A configured requirement must change from a different baseline value to its expected value during the current input episode. Requirements read fields on a unique, active object and a unique, enabled component. Boolean, numeric and concrete reference-type expectations are supported; properties/getters are deliberately not executed.

Edit Mode profile generation attaches supported discovered reference-type changes and speed-modifier values to matching movement/rotation checks. Matching uses the exact target, normalized control path, control value and phase. Generated requirements refresh on regeneration; manually configured requirements remain. Discovered source evidence is retained in the editable requirement. Existing specific effect adapters retain their own outcome checks.

Motion cannot replace a required state transition. Unchanged expected states fail attribution; unavailable or already-satisfied state evidence prevents a new transition verdict and leaves an otherwise passing response untested. Existing failures are not hidden. Every input episode starts with fresh state evidence. If multiple states are required, all must be verified.

When both motion and state are verified, the response delay includes the later confirmation. Passive observations retain timing bounds; replay uses a frame-sampled estimate beginning at the injection request. Report wording explicitly distinguishes these engine observations from physical input-to-display latency. Player replay now also treats an observable but undelivered injected control as a failure, consistently with Editor replay, and uses the same pre-injection clock boundary.

Build linker preservation includes required component and reference types in armed Development Builds, including automatic replay with state requirements. Normal player focus guards remain enabled; the internal test seam supplies a focus predicate only to headless regression tests.

## Automated verification

Results: `interaction-state-results.xml`. The complete Edit Mode suite contains **233 tests** (217 existing tests and 16 added cases).

The new regressions cover unrelated movement with no expected state change, a verified state change, disabled/missing components, unknown fields, expectations already satisfied before input, attempt isolation, preservation of known failures, slower state-response timing, multiple numeric/reference requirements and JSON round-trip, exact discovery matching and regeneration, actual Editor and player replay routines, passive capture and player report transport/scoring.

Replay consistency cases execute the Editor coroutine and the runtime player coroutine against the same generic in-memory target and Input System keyboard. They compare pass, fail and untested verdicts and numeric credit. Passive tests compare serialized player scoring with Editor scoring. These are automated runtime-path tests inside the Unity Editor, not a new standalone executable or live gameplay-route capture.

No scene assets, game rendering settings, gameplay scripts or existing project profile assets were edited. Tests create and destroy generic in-memory objects in the isolated QA project.

## Scope and limits

This is stronger correlation, not proof of exclusive script-level causation. A third-party system could still produce the expected state and motion within the same input window. Discovery attaches only its supported patterns; arbitrary project code does not receive inferred state expectations. Checks without supported state expectations are explicitly labelled motion/input correlation only.

Additional state requirements on release/hold tester capture are explicitly untested until phase-specific state attribution is implemented. Existing release/hold motion timing remains available without those additional requirements. No end-to-end hardware latency measurement is claimed.
