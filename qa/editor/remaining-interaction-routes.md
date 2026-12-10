# Remaining interaction route audit

10 December 2026. Package-level changes; no scene or project gameplay script changes.

## Original 16 routes

| Logical route | Binding evidence | Finding and action |
|---|---|---|
| UI Cancel | `*/{Cancel}` | Default UI-module transport; no active scene UI handler found. Remains unresolved, not passed or removed. |
| UI Click | Mouse, pen, touch, XR trigger | Same infrastructure limitation; four alternate bindings. |
| UI MiddleClick | Mouse middle button | Same infrastructure limitation. |
| UI Navigate | Keyboard, gamepad and joystick directions | Same infrastructure limitation; 21 alternate bindings. |
| UI Point | Mouse, pen, touch positions | Same infrastructure limitation; three bindings. |
| UI RightClick | Mouse right button | Same infrastructure limitation. |
| UI ScrollWheel | Mouse scroll | Same infrastructure limitation. |
| UI Submit | `*/{Submit}` | Same infrastructure limitation. |
| UI TrackedDeviceOrientation | Tracked orientation | Same infrastructure limitation; no XR outcome inferred. |
| UI TrackedDevicePosition | Tracked position | Same infrastructure limitation; no XR outcome inferred. |
| Horizontal | Legacy joystick axis 1 | Same source action as discovered left/right movement. Required logical routes now alias the evidenced movement phases; this physical binding remains unverified. |
| Vertical | Legacy joystick axis 2 | Same source action as forward/backward movement. Same alias correction; no hardware pass. |
| Jump | Legacy joystick button 3 | Same source action as the existing jump requirement. Same alias correction; no hardware pass. |
| Sprint | Left/right Shift | Discovery missed a ternary multiplier used in a movement write. New reusable adapter reads the authored multiplier and requires both matching state and measured speed gain from a steady baseline. |
| Command | Q | Discovery missed guarded queue insertion and immediate dequeue/handoff. New reusable adapter verifies a new accepted object in the queue or active handoff field. This is command acceptance, not command completion or proof of every branch. |
| Secondary fire | Left Alt, right mouse, joystick button 1 | No active statically linked consumer of the provider member found. Remains unresolved with source evidence. Disabled legacy source or possible dynamic/reflection consumers cannot certify a working effect. |

UI findings are scene-snapshot evidence: inactive, runtime-created and custom handlers remain unknown. A transport binding alone cannot establish a user-facing outcome. The plugin retains these eleven unresolved logical requirements (ten UI and secondary fire) rather than claiming complete fidelity. Applicability and additional supported outcome adapters remain work to resolve; these are not eleven proven broken gameplay behaviours.

## Shared changes

Edit Mode discovery generated the speed modifier using the scene's authored 1.5 multiplier and its actual field-to-movement expression. Runtime verification requires at least 0.12 seconds of steady pre-input movement, a matching changed modifier, and measured planar speed at least the configurable fraction (default 90%) of baseline times multiplier. A state-only change cannot pass. These stability/tolerance values are provisional adapter requirements, not universal standards.

Queue discovery follows a typed `Queue<T>.Enqueue(new ...)` in the input consumer and an optional `field = queue.Dequeue()` handoff. Passive compiled method hooks compare before/after object sets. A guarded invocation that accepts nothing remains unexercised. The observer does not invoke project methods or inject inputs. Queue acceptance does not establish which navigation/build procedure eventually completes.

Source-linked legacy alternatives now retain their own unverified binding observations while referencing already-existing logical requirements. This removes three duplicate requirements; no keyboard observation is rewritten into a joystick result. Platform-specific input requirements remain independently enforced. Press/release definitions also retain separate identities during discovery deduplication.

The generated SampleScene profile now has 35 required logical phase/effect routes: 13 movement phases, eleven supported effects, and eleven unresolved routes. Three unverified legacy joystick alternatives remain visible separately. This denominator change is deduplication, not three new measured passes.

## Verification status

200/200 Unity 2022.3 Edit Mode regression tests passed, covering field-to-movement inference, speed state without acceleration, observed acceleration, queue/handoff acceptance, guarded no-ops, and alternative-binding requirements. Through XFAM's Generate profile in Edit Mode, live SampleScene generated the sprint and queue definitions and retained the detailed UI/secondary-fire reasons. All 52 scene/gameplay source files still match the pre-task hash snapshot.

Fresh Editor and Windows player tester-led captures are pending. No live verdict or final Interaction Fidelity/XFAM score is claimed for these new adapters yet.

## First live Editor result

XFAM's Finish gameplay capture saved the tester-led run at `2026-12-10T21:24:03Z`. It measured 18/35 required routes. The measured-subset mean is 99.66/100; full Interaction Fidelity and total XFAM remain pending. Procedural Fidelity is 65.58/100 with 7/30 automated outcomes.

Despite the tester exercising Shift and Q, both new effect routes retained their initial “Supported, not exercised” descriptions, with zero recorded context attempts or timings. No live pass or gameplay failure can be inferred for these adapters from this packet. The root cause is not established by its saved evidence. Four existing movement-phase requirements also lack measured evidence in this run, so it is not comparable to a complete repetition of the previous supported route set.

The plugin now records observed input-edge counts and explicit target/component/control readiness reasons, so future captures distinguish missing controls, missing/disabled runtime components and an available observer waiting for input. These diagnostic changes passed the 200-test regression suite. A fresh Windows capture is being built through XFAM to obtain that evidence; no scene or project scripts were changed.

The first player build attempt failed with an Editor/player serialized-class-layout mismatch while package edits were awaiting Editor reload. The Editor assemblies were refreshed before retrying. The desktop launcher now defers its build out of the Inspector drawing callback and rejects a launch while Unity reports compilation/import in progress. This also addresses the layout/scroll-view errors caused by synchronous builds inside OnGUI. The earlier Editor evidence is retained as untested rather than being upgraded after these changes.

The refreshed Windows Development Player then built and launched successfully through XFAM, token `03e03bafc5a24330a101c79bd5c9d12a`. Its capture includes the new readiness/edge diagnostics; gameplay verdicts and automatic final import remain pending tester completion.

## Player import and missed-input clarification

The tester clarified that Q and Shift were forgotten in the player run. Token `03e03bafc5a24330a101c79bd5c9d12a` imported automatically; original player and Unity Library packet hashes both equal `AF065C2AE8FC408D1CC6CA8A1E54A08C95B23203FD533ADAC8A8DE8E2E936BF4`. Packet timestamp is `2026-12-10T21:33:52Z`. Required route sets and procedure definitions match the Editor snapshot exactly.

Both Shift bindings and Q report resolved targets/components and input controls, with zero observed input edges and zero context attempts. Their Untested verdicts are consistent with the omitted actions, not demonstrated adapter failures. This player run does not verify sprint acceleration or queue acceptance, and does not establish why the earlier Editor run lacked evidence.

| Result | Editor | Windows player |
|---|---:|---:|
| Measured required interaction routes | 18/35 | 19/35 |
| Passing / failed measured routes | 15 / 3 | 16 / 3 |
| Measured-subset mean | 99.66/100 | 99.70/100 |
| Sprint and command acceptance | Untested | Untested; no input edges |
| Complete Interaction Fidelity / total XFAM | Pending | Pending |
| Procedural Fidelity | 65.58/100 | 64.25/100 |
| Automated procedure coverage | 7/30 | 6/30 |

The player lacks the Editor's verified locked re-approach/closed-door outcome; it remains untested. No order violations, timeouts or runtime errors were recorded in either run. The differing supported subsets and tester actions do not establish a runtime scoring discrepancy. All 52 scene/gameplay source files remain unchanged. A short exercised sprint/Q rerun is still required before claiming live verification of those adapters.

## Route reference

Repeat isolated W/A/S/D press, hold and release plus jump. In clear space, walk forward until steady, keep W held, hold Shift for roughly one second, release Shift while still walking, then release W. Aim at a valid ground surface and press Q to exercise command acceptance. Repeat look, weapon switching, firing, pickup/drop, keypad and the two pressure-pad branches. Finish through XFAM in the Editor and with F8 in the player.
