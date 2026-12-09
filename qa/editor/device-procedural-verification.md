# Shared Editor / development-player procedural evaluator — 9 December 2026

Windows Development Player gameplay verification completed; physical Android verification remains pending.

The gameplay trace, scored-check model, repetition, evidence, coverage, reset handling and attempt aggregation are now runtime-compatible. The only AnimatorController asset inspection remains under UNITY_EDITOR; players query runtime parameters. Editor-only discovery and UI remain in the Editor assembly.

Prepared captures export the selected profile's exact checks JSON and four XFAM weights. Development players record real gameplay through ProcedureCaptureSession; scene reloads create independent attempts. F8 or the player Finish button saves the session into the device report. Desktop and Android workflows import completed gameplay reports automatically. Input replay is not injected during tester-led procedural capture.

Device imports validate scene, runtime platform and captured definition identity, then use the shared scoring code. Activation milestones are diagnostics, never a replacement procedural score. Existing reports lacking gameplay evidence remain Pending. Runtime methods without usable observation hooks remain explicitly unsupported. Development-build method hooks and generated linker preservation support reflected state without changing gameplay source files.

151/151 Editor regression tests passed before the native development build, including serialized transport parity, reset/failure retention, invalid snapshot/scene/platform rejection and legacy milestone-only reports.

A native player build exposed an additional Editor-only guard on the scored-report model; this was removed. Native build verification continues. ADB currently reports no connected Android device, so no Android hardware verification is claimed.

## Live SampleScene result

The tester completed both pressure-pad branches and pressed F8. The saved WindowsPlayer packet was imported through XFAM's Import device performance report button. Its Procedural Fidelity displayed in Unity is 60.92/100, matching the player-recorded score. The saved Editor capture is 65.58/100; these are separate play sessions, not identical observations.

| Measurement | Saved Editor capture | Windows player capture |
|---|---:|---:|
| Configuration | 29/32 | 29/32 |
| Connectivity | 100% | 100% |
| Automated execution coverage | 7/30 | 9/30 |
| Tester assessed | 0/30 | 0/30 |
| Supported but untested | 6 | 4 |
| Unsupported candidates | 17 | 17 |
| Procedural Fidelity | 65.58 | 60.92 |
| Total XFAM | 87.93 | Pending |

Player lock, unlock, legacy unlocked-door outcome, locked re-approach (2.00 seconds), key unlock and keypad-open outcomes passed. Four reset windows did not erase the verified locked re-approach pass. The separately configured fresh unlocked-approach rule timed out three times; this finding remains visible and needs further investigation before attributing it to gameplay rather than observation. The player reports eight passing outcome definitions, one failing definition and 21 untested definitions (17 unsupported plus four supported untested). No runtime errors were recorded.

Player Visual is 93.75, Performance 100.00 and Interaction remains untested because tester-led input has no attributable virtual replay response evidence. Total XFAM is therefore Pending: 54.29 earned of 65 verified weight points. No missing interaction result is replaced with an Editor result or presumed pass. Weights are visual 15, interaction 35, procedural 25, performance 25.

An importer defect was found: Unity JSON deserialization materialized an empty nested gameplay record in the metrics-only packet, causing polling to finish prematurely. Desktop and Android import polling now require a timestamped, scene-bearing capture with a matching procedure snapshot. The completed F8 packet was recovered without replay or evidence edits. All seven focused transport/import/evaluator tests pass, including the new empty-record regression. A new end-to-end automatic polling run after this fix has not yet been performed.

All 73 scene/gameplay script hashes in the existing two-project baseline remain unchanged. No scene edits or custom project scripts were used.
