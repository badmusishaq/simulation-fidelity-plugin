# Procedure configuration verification

12 December 2026 · isolated Unity 2022.3.6f1 QA project.

## Shared configuration rules

- Required Rigidbody2D components and attached bodies of required Collider2D components must have `simulated` enabled. Required 3D bodies must detect collisions.
- Explicit collision-pair requirements select 2D/3D and contact/trigger/any mode. The runtime checks eligible collider pairs, enabled state, simulation/detection, body type, layer exclusions, per-pair exclusions, same-body exclusion and supported 3D mesh-collider restrictions. It does not require spatial overlap: this is configuration eligibility, not execution evidence.
- Required serialized-reference rules identify the exact owner component and field. Null/missing references, empty collections, null collection entries, wrong explicitly expected scene objects and unsupported/nonserialized members fail with object-level reasons. Active/enabled targets are an explicit option; inactive UI references are not automatically invalid. Getters and gameplay methods are not invoked.
- New requirements flow through the existing participant scorer and alternative-group evaluator. Every failed participant affects Configuration; an eligible alternative still allows the observer outcome to pass.
- Configuration-valid rows explicitly qualify their scope as configured requirements only. Empty collision/reference lists are unspecified, not complete dependency validation.

## Discovery and editing

Supported 2D tag-contact, approach and carry relationships generate collision requirements. Only resolved direct collider relationships are inferred; arbitrary physics callbacks and compound hierarchies are not guessed. Reference inference supports explicit Required attributes and conservative unconditional dereferences in an identified procedure method, excluding guards and fields assigned by code. Optional fields remain optional. The plugin window exposes editable rule lists, and the profile's serialized participant model contains the same rules. The build linker includes reference-owner types for armed procedure captures.

## Regression verification

Results are in `procedure-configuration-results.xml`: **254/254 passed, zero failures**. The suite includes 21 new configuration cases in addition to the existing 233 cases.

Coverage includes 2D simulation, 3D collision detection, layer exclusions, ignored collider pairs, trigger/contact mismatches, static/static pairs, missing partners, required reference assignment, exact target matching, unsupported/nonserialized fields without invoking getters, collection completeness, explicit enabled-target rules, conservative discovery, alternative execution and Editor/player-profile transport/scoring consistency.

The player consistency tests serialize the same requirements through the capture settings model, evaluate them with the shared runtime trace, compare object-level verdicts/reasons and Procedural Fidelity, and round-trip the captured report. This is runtime-evaluator and transport verification inside Unity's Edit Mode suite; no new standalone executable or physical-device gameplay capture is claimed.

The expanded suite exposed an existing test fixture whose synthetic polling timestamps could overlap real Input System event timestamps. Poll-only fixtures now use a separate clock range; production timing logic was unchanged.

Tests create and destroy in-memory objects in the isolated QA project. Layer-matrix overrides used by tests are restored in finally blocks. No game scene assets, game scripts, rendering settings or live project profiles were modified.

## Boundaries

Configured rules are not a complete static proof of arbitrary gameplay. Custom collision filters, runtime-created dependencies, nested managed serialized graphs, platform-specific physics extensions and arbitrary source patterns need additional adapters or explicit requirements. Pair eligibility does not prove a contact, and a non-null reference does not prove its intended semantic behaviour. Execution observations and coverage remain separate.
