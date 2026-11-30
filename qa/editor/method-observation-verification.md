# Method observation and report UI verification — 30 November 2026

## Reusable package changes

- Edit Mode discovery recognizes an integer increment/decrement at the start of a parameterless instance `void` method, optionally inside one boolean field guard. Expectations are generated from that expression and remain editable. More complex preconditions stay diagnostic.
- Source `GetComponent<T>().Method()` call sites are listed as candidates, not asserted as executed hand-offs.
- An Editor-only IL postprocessor adds dormant entry/normal-return hooks to eligible source methods that write integer fields. Capture matches actual receiver instances and method identities, samples preconditions at entry, and verifies the independent before/after outcome through the shared evaluator. Methods are not invoked by XFAM to manufacture a result.
- Original source files, scenes and assets are not rewritten. Editor compilation outputs are instrumented; player compilations are excluded. Cecil is a declared UPM dependency (`com.unity.nuget.mono-cecil` 1.11.4). CodeGen assembly naming follows Unity's compiler convention: https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Editor/Mono/Scripting/ScriptCompilation/UnityCodeGenHelpers.cs
- Guard-blocked calls are observed but do not start an applicable outcome window. Unchanged repeated calls are compressed into time/frame spans. Changed states and method entry/return details remain separate.
- Integer observations display numerical transitions, rather than a boolean representation of their comparison.
- Capture finalizes and unsubscribes when its observer is disabled/destroyed by a scene unload or Play Mode exit. It retains collected evidence with a visible interruption warning; it does not stitch separate scene runs into a purported uninterrupted procedure.

Scope: currently parameterless, nongeneric, instance `void` methods with supported integer mutations. Coroutine state machines, arbitrary parameters/returns, complex conditions, full call-graph proof and player/device method instrumentation are not covered. Compilation warnings and unavailable instrumentation must not be treated as evidence of executed methods. Installing/removing code-generation support requires a Unity recompilation. Capture adds observer overhead; this is not a zero-overhead profiling claim.

## UI root cause and fix

Unity's foldout drawing uses the global Inspector label width, even when its layout row is wider. Combining that with wrapping and a single-line row caused narrow wrapped headings and overlapping subsequent text.

The shared report foldout now reserves measured row height and scopes `EditorGUIUtility.labelWidth` to that row, restoring it afterward. Report content tint is scoped/restored too. Normal text uses readable theme colours; failure text stays red in all normal, hover, focus and selected states. Rich-text formatting is disabled for these controls.

Verified visually in Unity 6 (6000.0.29f1) with the existing SampleScene Android report: `Render scale recommendation report` and `Performance report details` display fully and remain red when failed, both expanded and collapsed. No render scale, reference, scene or gameplay setting was changed. The same shared drawing path is used in Unity 2022.3.6f1's Awesome Platformer report.

## Tests

Unity 2022.3.6f1: **31 cases passed, 0 failed**, including 27 package cases and 4 compiled-method integration fixture cases. Results: `procedural-evaluator-results.xml`.

Coverage includes direct mutation discovery and rejection of ambiguous conditions, wrong-tag contacts, independent deltas, unsupported observations, out-of-order triggers, timeout/partial coverage, failure colours in both skins, real instrumented entry/return, guard rejection, early returns, original thrown exceptions, and finalization/unsubscription through the disable lifecycle entrypoint.

The extra integration fixture is in `qa/fixtures~/method-observation`. Copy its files into an isolated Unity test project's Assets folder, install the local XFAM package and Unity Test Framework, enable the package in manifest `testables`, then run EditMode tests. The fixture must compile from Assets to exercise the same source instrumentation gate as a consumer project. No fixture scripts were added to Awesome Platformer. The disable regression explicitly invokes the lifecycle entrypoint because runtime MonoBehaviours do not receive normal lifecycle callbacks in EditMode preview scenes; the live run below separately verified interruption handling.

## Live Awesome Platformer result

Used `RandFidelityProfile` through XFAM. Its pre-existing visual baseline was retained. A fresh project-profile run measured Visual, Interaction and Performance at 100. The other profile (`FidelityProfile`) had no rendered baseline and correctly remained visually untested; no new baseline was approved to bypass that.

Discovery generated a check for `Player / PlayerDamage.DealDamage()` with `canDamage == true` and an expected decrease in `lifeScoreCount`. It also found source call-site candidates in the enemy/projectile scripts.

The first live attempt exposed an observer-lifecycle bug after scene reload; that attempt was not accepted as a final result. After fixing and regression-testing cleanup, the next tester-led capture finalized with an interruption warning and retained:

| Measurement | Actual report |
| --- | --- |
| Damage outcome | Pass: method observed and life counter **3 → 2** |
| Method evidence | Entry and normal return at **4.36 s / frame 2375** |
| Cooldown evidence | **4.36–6.36 s / frames 2376–3460**, 1085 repeated blocked calls compressed into a span |
| Later damage | Normal-return timeline includes **2 → 1**; subsequent death/reload interrupted the scene segment |
| Diagnostic observation | Frog jump counter **0 → 1**, untested for procedure execution |
| Coin / boss outcomes | Untested in this captured segment |
| Configuration | **8/8 valid, 100%** |
| Execution coverage | **1/4 configured definitions, 25%** |
| Procedural Fidelity | **70.00/100** |
| Total XFAM | **92.50/100**, shown in Unity |
| Order violations / timeouts / runtime errors | **0 / 0 / 0** |

Procedural score remains `0.40 × configuration + 0.20 × prerequisite validation + 0.40 × execution`. Prerequisite validation is 100% for these definitions, which have no declared prerequisites; this is not proof of the entire game's branching connectivity. Total uses weights 15/35/25/25 and the fresh project-profile scores for the other dimensions. The report explicitly retains the interrupted, partial scope. The tester's later visible coin collection was not present as a contact event in the retained segment and was not credited retroactively. There is no claim that every procedure in the project has been discovered or verified.

Scene assets and project scripts remained unchanged. Profile generation, measurement and capture were run through XFAM. The report remains available in its Unity window.
