# False-pass safeguards verification

## Changes

- Visual comparison retains approved UI paths and texture inputs in its denominator. Removing requirements from the observation cannot remove their weight. A complete inventory with missing required textures fails; unavailable/truncated inventory is unverified. An empty legacy texture reference cannot certify newly observed texture inputs. Sprite textures are now included in captured inputs. Approved references are not changed automatically.
- Editor and player gameplay-response scoring share the same delivery, quiet-baseline, distance and response-time gates. Motion without observed input cannot pass. Up to three no-input windows allow residual motion from a preceding replay to settle; persistent autonomous motion remains untested. Latency is a sampled response-onset estimate.
- Ordinary procedural outcomes retain separate occurrences. A failure remains a failure after a later pass; an unfinished occurrence cannot borrow an earlier pass. Animation/completion evidence belongs to the current outcome window. Supported synchronous field-mutation methods are checked at return, so a later invocation cannot satisfy a no-op invocation.
- A required empty layer mask means Nothing, not an omitted requirement. The Inspector distinguishes Require layer mask from Allowed layers. Existing nonzero masks remain enforced. Refresh required-object discovery to populate the explicit requirement flag for inferred masks.
- Initial active objects and simultaneous activation samples cannot prove execution order. Editor/player activation diagnostics share the same transition-order evaluator. Legacy device reports without transition evidence remain untested.

## Repeatable verification without modifying a game

In XFAM, expand **Profile setup and references** and select **Verify scoring safeguards**. Open the assigned scene first. The window uses copies of saved rendered evidence and a temporary observer bound read-only to an existing enabled component. It tests removed UI/texture evidence, absent input, autonomous baseline motion, repeated pass–fail–pass observations, and an explicit Nothing mask.

These are clearly labelled isolated counterexamples. They are not gameplay coverage, do not change any scene object, do not invoke gameplay methods and do not save synthetic results into capture history. With a reference containing no texture requirements, a labelled fixture can use an existing scene sprite texture; it does not approve or replace the reference.

## Regression results

Unity 2022.3.6f1: **108/108 Edit Mode tests passed** in `false-pass-results.xml`. Added coverage includes missing UI paths and textures, unavailable/truncated evidence, empty legacy texture references, undelivered input despite movement, automatic baseline motion, partial/late response credit, repeated outcome failures, unfinished later windows, independent synchronous method calls, explicit empty/nonempty/omitted layer masks, activation-order ambiguity and non-mutating in-project verification.

## Awesome Platformer — Unity 2022.3.6f1

Verified the installed package and isolated safeguards through XFAM in Gameplay:

- Removing required UI from copied observation data produced **Fail, Visual 75/100**.
- Undelivered input despite motion produced Fail; autonomous baseline movement produced Untested.
- Three synthetic observations on an enabled scene behaviour produced two passes and one failure; the aggregate remained failed.
- A Nothing layer-mask requirement failed configuration while the independently observed enabled-state execution passed. The isolated Procedural Fidelity score was **60/100**, confirming configuration still contributes.
- The stored visual reference has no material-texture requirements. Its absence is disclosed rather than claimed as real-project texture coverage; the reusable synthetic regression and scene-sprite fixture exercise texture removal.

## SampleScene — Unity 6 (6000.0.29f1)

Ran the actual project profile through XFAM without profile/reference approval or scene/script edits. After the bounded settling change, **all nine configured gameplay-response checks passed** with observed input delivery and quiet baselines, including W, arrow/letter movement and Space jump. Visual and Performance passed their configured checks. Procedural gameplay coverage and a complete total are not inferred from this profile-only run.

Verified the same isolated safeguards through XFAM:

- Removed UI: **Fail, Visual 75/100**.
- Removed approved texture inputs: **Fail, Visual 75/100**.
- Absent input and autonomous movement could not pass.
- Pass–fail–pass observations retained the failure.
- Nothing mask: Configuration failed, independent execution passed, isolated Procedural Fidelity **60/100**.

The isolated score is not SampleScene's overall gameplay score. Existing Android captures were not rerun on a device; legacy activation-only results cannot establish verified execution order.

## Integrity

The pre-verification SHA-256 inventory covered 73 `.unity`/`.cs` files across both projects. All remained unchanged. No custom scripts were added to either project. Existing approved visual references were retained. All implementation changes are inside the reusable XFAM package; tests and this verification record are in the plugin repository.
