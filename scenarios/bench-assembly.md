# Bench assembly prototype

This fixture tests a keyed insert on a virtual bench. The player uses an arrow on the insert and a notch on its socket to identify the intended orientation. The reference is this authored design, revision 0.1.0. The scenario measures conformance to that design. A study of player comprehension or skill transfer would require separate outcome data.

## Setup and expected behavior

Use a Windows Unity standalone development build at 1920 × 1080 with a keyboard, fixed inspection camera, and a 60 Hz test configuration. Record the actual refresh rate, frame pacing settings, engine and build versions, hardware, and active variant with each run. The camera must show the insert arrow and socket notch as distinct shapes even without color. Keep the fixture in view at reset. Approve and save one baseline screenshot at this pose when the scene exists.

| Input | Behavior |
| --- | --- |
| E | Rotate the unseated insert by 90° clockwise from the inspection camera’s perspective. Wrap the angle at 360°. An angle within 5° of the 90° target is aligned. |
| Space | Seat the insert when aligned. Otherwise keep its state and show “Align the insert first.” |
| L | Lock a seated insert. Before seating, keep its state and show “Seat the insert first.” |
| R | Reset the state, angle, and feedback. Keep the active variant. |

Show the current state and the control hints. Ignore held-key repeats and reject assembly actions that would move a seated or locked insert backward. Capture reset as a run boundary.

## Run protocol

Run the baseline first on the target machine. Apply one variant at a time, starting from the same scene, camera, and device settings. Run each check independently so a failure in one check leaves the others interpretable.

| Check | Steps and evidence |
| --- | --- |
| VIS-01 | Reset and capture the inspection view. At native resolution, the reviewer marks pass when the full arrow and notch are visible and distinguishable. Save the image and verdict with the run. A missing capture or pending review is untested. |
| INT-01 | Reset and send one E press and release through the production keyboard binding. Log the physical key event, action count, and resulting angle. Require exactly one Rotate action and 90° ± 0.5°. An observed key press with no Rotate action is a failure. A missing input trace leaves the check untested. |
| PROC-01 | Reset before each of the three paths in the profile. Dispatch semantic actions at the same boundary used by the input binding so this check can run independently of keyboard mapping. Record each action, accepted or rejected result, and resulting state. Assert the listed sequence in order. Stop a path at its first mismatch and retain the expected and observed transitions. |
| PERF-01 | Reset to the same inspection scene, allow five seconds of warm-up, then collect 600 consecutive intervals between monotonic main-loop frame timestamps with no user input. Over-budget means strictly above 1000/60 ms. Pass if at most 30 of 600 intervals exceed the budget. Record p95 and p99 in milliseconds using nearest rank, plus the over-budget count and fraction. An incomplete run is untested. |

Frame intervals here measure engine-observed pacing. Run the baseline three times to establish repeatability. If it regularly misses budget, inspect the device and pacing settings and report the result. The 5% limit is a provisional prototype threshold. For the timing regression, delay every tenth measured interval by holding the main loop for 35 ms before the timestamp that closes that interval. Keep the delay outside warm-up and other checks. Expect at least 60 over-budget intervals if all injected delays land in the capture window.

## Expected regression results

| Variant | Change | Expected finding |
| --- | --- | --- |
| hidden-alignment-cue | Hide only the arrow renderer. Keep the geometry state, notch, and workflow intact. | VIS-01 fails. The reset screenshot shows the notch and an absent arrow. |
| wrong-rotation-binding | Bind Rotate to Q while the profile and visible hint still specify E. | INT-01 fails. The E press is recorded, Rotate occurs zero times, and the angle stays at 0°. |
| lock-before-seat | Allow Lock from Aligned while keeping the valid seated path. | PROC-01 fails on the early-lock path. Expected rejected / Aligned. Observed accepted / Locked. |
| repeated-frame-spikes | Inject the delay only during the performance segment. | PERF-01 fails. More than 30 intervals exceed 16.67 ms using the exact budget from the profile. |

When the baseline passes, each variant should produce exactly its named failure and three passes. Repeat the baseline after variant runs to check for retained configuration or drift. Each report should show the check ID, expected result, observed result, status, and evidence. A failed critical check fails the scenario. If no critical check fails and any applicable critical check is untested or unsupported, the scenario is incomplete. Record a reason for unsupported or inapplicable checks. All four checks apply to this profile.

## Unity prototype

The package runs this fixture in Play Mode and opens the report in the Editor. The selected build target and observed run environment appear separately. The automated interaction check uses a simulated key at the sample's binding boundary. The physical-key protocol above remains available for manual testing. Game view dimensions and Editor frame pacing come from the current Editor session. Use a player capture to measure target pacing.

The fixture thresholds and result expectations are draft acceptance criteria to calibrate on the target machine.
