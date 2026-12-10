# Reusable interaction-effect verification — 10 December 2026

## Implementation

Edit Mode discovery follows input-provider members and component references into supported consumer patterns. It generates editable effect definitions with binding, exact owner/component, expected effect, source evidence and a stable route identity. Supported patterns include transform rotation, replacement of a strategy/reference with a specific type, pickup attachment and removal, moving physics-object spawning/activation, and a selected object's event hand-off to a boolean/Animator receiver state.

The same runtime observer is used in Editor tester-led capture and Development Players. It observes physical controls, state changes and compiled method entry/exit hooks. It does not invoke gameplay methods, move objects or add project source scripts. Reflection metadata is preserved for armed development captures. Hooks are dormant without capture listeners.

Mouse pitch uses local rotation and an inferred axis, so inherited yaw cannot satisfy pitch. Rotation requires a quiet pre-input sample. Duplicate input providers are not guessed when their references are ambiguous. Context-dependent interactions whose required method never executes remain untested; a method that executes without its required effect fails. Keypad hand-offs respect the receiver's discovered boolean guard. Strategy checks require a different reference of the expected type, rather than an already-selected default. Repeated failures remain visible.

Unmapped input deliveries are retained as unsupported observations. Their routes remain in coverage and prevent a complete interaction/total XFAM score. Movement bindings already represented by generated displacement checks are deduplicated. Alternate physical bindings can establish a shared gameplay-effect route, but unsupported effects cannot pass merely from input delivery.

## Verification so far

- 170/170 Unity 2022.3 Editor tests passed, including pitch/yaw separation, matching-input state change, exact receiver matching, attachment/event effects, actual failures, unexercised contexts and incomplete-coverage protection.
- Through XFAM's Generate profile in Edit Mode, SampleScene produced yaw, pitch, two strategy selections, pickup, drop, two firing strategy effects and a keypad hand-off. These are nine supported effect routes represented by 13 binding observations.
- Discovery retained 59 unresolved binding observations, including framework UI and unsupported input/effect patterns. These are not measured passes or configuration failures.
- All 52 scene/gameplay source files in the current project snapshot remain unchanged.

## Live captures

XFAM built and launched the Windows Development Player, token `89a9da8c76394157910d1ad79046f276`. The live overlay confirms attempt 1 and nine supported gameplay-effect routes, with 59 unresolved bindings disclosed separately. Tester-led completion, automatic report import and matching Editor capture are pending. No final live pass verdicts for the new capabilities are claimed yet. Android/iOS hardware verification is not part of this Windows run.

### Completed player capture

The tester finished the Windows build and F8 saved its gameplay evidence. The imported token matches, and the Library PlayerCaptures file is byte-identical to the original player packet: automatic import verified without manual intervention.

All nine generated gameplay-effect routes recorded Pass: player yaw, camera pitch, strategy selection 1 and 2, bullet firing, rocket firing, attachment/pickup, detachment/drop and keypad-to-door Animator hand-off. The mouse-button firing alternatives supplied the two shooting verdicts; unexercised Ctrl/joystick alternatives remain untested.

Overall interaction coverage is 13/70 required routes: nine new gameplay effects and four movement responses. Jump has no attributable captured response. Fifty-nine unsupported binding observations represent 56 distinct unresolved routes. The complete Interaction Fidelity and XFAM total therefore remain Pending; no full score is claimed by averaging only the measured subset. Procedural Fidelity is 66.92, with 8/30 automated outcomes, five supported untested, 17 unsupported, zero gameplay timeouts and zero runtime errors.

A reporting defect was found: later unexercised input windows could overwrite the text of a previously scored effect. It did not alter the scored verdict. The runtime now preserves scored descriptions and counts unexercised windows separately; the report labels legacy contradictory descriptions without rewriting the original packet. The strengthened 170-test suite passes. Matching Editor capture is the next live step.

### Completed Editor comparison

The tester repeated the full route in Unity. Finish gameplay capture was clicked in XFAM, saving the report and allowing XFAM to exit Play Mode. The captured procedure definition matches the player's snapshot exactly.

| Result | Windows player | Editor |
|---|---:|---:|
| New gameplay-effect routes passing | 9/9 | 9/9 |
| Movement/jump routes with measured verdicts | 4/5 | 5/5 |
| All required interaction routes measured | 13/70 | 14/70 |
| Unsupported binding observations | 59 | 59 |
| Distinct unresolved routes | 56 | 56 |
| Full Interaction Fidelity | Pending | Pending |
| Procedural Fidelity | 66.92 | 66.92 |
| Total XFAM | Pending | Pending |

Both observed yaw, pitch, both weapon-mode selections, bullet and rocket firing, pickup/attachment, drop/detachment and keypad-to-door hand-off at score 1.0 for those individual effect observations. Unexercised alternate shooting controls are not substituted for measured inputs; the left-mouse bindings supplied firing evidence. Editor movement and jump observations passed at score 1.0. Player movement retains partial/failed threshold attempts and jump has no attributable evidence. Those differing observations do not establish an engine/player input defect.

The Editor effect descriptions retain the scored evidence when later inputs occur outside the relevant context. Unexercised context counts remain separate from failures. Both procedural reports retain 29/32 valid configuration checks, 8/30 automated outcomes, five supported untested and 17 unsupported, with zero timeouts and runtime errors. No manual verdicts were added.

All 52 scene/gameplay source files in the current project snapshot remain unchanged. Verification establishes these supported adapters on SampleScene in Editor and Windows Development Player, not universal support for arbitrary Unity architectures or a new mobile verification.
