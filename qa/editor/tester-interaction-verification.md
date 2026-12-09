# Tester-led interaction response capture — 9 December 2026

Live verification in progress. No final gameplay scores are claimed yet.

XFAM now attaches a passive package observer during tester-led Editor and Development Player capture. It reads configured physical controls through Unity Input System, records a quiet pre-input sample, then observes directional displacement or rotation on the configured target. The response uses the same InteractionResponseScore distance and latency formula in both paths. It never injects input, changes a scene, moves the target, or adds a project gameplay script.

The observer rejects overlapping controls for the same target/response type, focus loss, missing/inactive targets, unavailable controls and motion before a qualifying quiet baseline. Idle motion is measured relative to elapsed time so high frame rates do not make drift appear stationary. Unexercised routes remain Pending. InputDelivery-only discoveries do not establish a gameplay response. Measurements show response size, frame-sampled onset latency and isolated-attempt count; they establish input/response correlation rather than proof of internal script causation. Failures remain in subsequent attempt aggregation.

Reports preserve the input observations and route requirements. Player F8 completion writes them into the existing tokenized packet for automatic import. Editor tester-led captures save the same evidence with their gameplay report. Each required route must have a measured verdict before a final Interaction score and XFAM total can be produced; missing platform routes still fail. Alternate bindings for a route can supply evidence without requiring absent hardware to be exercised.

159/159 regression tests passed, including observed-input response, rejection of motion without input, rejection of high-frame-rate autonomous drift, missing route handling and equal scores after player JSON transport.

A setup player confirmed live interaction-response counting and saved movement measurements on F8. The final player rebuilt through XFAM with the frame-rate-independent idle check is recording token `ab2a0c5f49c842e39e6978dae0ab8d40`. Its live overlay shows attempt 1 and interaction response counting. Fresh player results, automatic import, and the subsequent live Editor comparison await tester completion. The existing 73 scene and gameplay source hashes remain unchanged.

## Player completion

The tester completed movement, jump and both branches and pressed F8. The imported token matches the final player token and its Library report is byte-identical to the saved player packet. No manual import was used. Five gameplay routes have measured evidence, with no outstanding or missing platform routes. Jump passed at 100%; movement attempt averages were Right 80.30%, Left 93.65%, Forward 95.31%, Backward 83.59%. Short-response failures remain in the averages; they are observations against the configured threshold, not proof of a broken binding or script.

An export metadata bug was found: required routes were populated from the remaining unprepared-route list, which is empty when every route can be prepared. New exports now preserve the complete configured route list separately. For this existing packet, the shared player scorer reconstructs requirements from captured binding route IDs and outstanding route IDs, retaining all measurements and explicitly labelling the recovery. A regression verifies outstanding routes cannot disappear during recovery. 160/160 tests pass.

After recompilation Unity shows Interaction 90.57/100, Visual 75.00, Procedural 66.92, Performance 100.00, total XFAM 84.68/100. The prior assumed visual value is not reused. Matching live Editor capture is the next verification step. All 73 scene/gameplay script hashes remain unchanged.

## Completed Editor comparison

The tester repeated movement, jump, key/keypad and both pressure-pad branches in the Editor. Finish gameplay capture was clicked through XFAM; XFAM saved the report and exited Play Mode. Unity displays:

| Dimension | Windows player | Editor |
|---|---:|---:|
| Interaction | 90.57 | 98.70 |
| Procedural | 66.92 | 66.92 |
| Visual | 75.00 | 93.75 |
| Performance | 100.00 | 100.00 |
| Total XFAM | 84.68 | 90.34 |

Both procedural captures report 8/30 automated checks, 29/32 configuration valid, 100% connectivity, five supported untested and 17 unsupported, with zero gameplay timeouts or runtime errors. No manual verdicts were added. Editor movement attempt averages: Right 100%, Left 100%, Forward 93.48%, Backward 100%, Jump 100%. The shared observer retains short-response failures, so differing human routes/press durations yield differing scores; this comparison does not establish an engine-versus-player input defect.

The Editor total combines this new interaction/procedural evidence with its existing visual/performance run. Those companion dimensions were not recaptured by Start tester-led capture. This is not a simultaneous four-dimension comparison: total differences include the different visual scores and companion capture times. Scene and gameplay scripts remain unchanged.

The Editor rendering path now also saves its combined scored result to report persistence (previously the visible override could leave the archived project result with the old interaction score), and labels the reused visual/performance run. The raw gameplay evidence and original player packet are unchanged.
