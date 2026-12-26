# Simulation Fidelity for Unity

Simulation Fidelity is a Unity package for measuring visual, interaction, procedural, and performance fidelity. Generate a profile from a saved scene, review the suggested checks, and capture evidence in the Editor or a Development Player. The bundled Bench Assembly scene demonstrates the workflow.

## Get started

1. Download the [v0.1.0 Unity package tarball](https://github.com/badmusishaq/simulation-fidelity-plugin/releases/download/v0.1.0/com.simulationfidelity.prototype-0.1.0.tgz).
2. In Unity 2022.3 or newer, open **Window → Package Manager → + → Add package from tarball** and select the downloaded file.
3. Open **Window → Simulation Fidelity**, create a profile, and assign a saved scene. Use **Generate profile in Edit Mode** to discover checks, then review and configure them before running the profile.

The [package guide](Packages/com.simulationfidelity.prototype/README.md) covers the bundled example, scoring, device capture, and verified render pipelines.

## Check repeatability on Windows

The three-run benchmark is available in the repository version. The published v0.1.0 tarball supports single captures only. To use the benchmark, clone this repository and choose **Add package from disk** in Unity Package Manager. Select [the package manifest](Packages/com.simulationfidelity.prototype/package.json).

With Windows x64 active, open **Run Test → Device**, choose **Windowed** or **Borderless**, set the resolution, and enable **Benchmark**. Select **Build and test desktop gameplay**. Unity launches the same build three times. Follow the same route each time, press **F8** to save, then close the player to continue.

**Report** shows the run with the median XFAM score, its evidence, and the spread across all three scores. A passing median can still have **low repeatability confidence** if the verdict changes or XFAM or Performance varies by more than five points. Confidence never changes the score.

Expand **Benchmark runs** to compare late frames, CPU work, and presentation waits. The [Windows benchmark guide](Packages/com.simulationfidelity.prototype/README.md#windows-gameplay-capture-and-repeatability) explains how to interpret the results and when the median is unavailable.

## Project resources

- [GitHub releases](https://github.com/badmusishaq/simulation-fidelity-plugin/releases) and [package changelog](Packages/com.simulationfidelity.prototype/CHANGELOG.md)
- [Discovery-to-capture integration fixtures](qa/fixtures~/discovery-capture/README.md) for Windows Development Players and Android
- [MIT license](Packages/com.simulationfidelity.prototype/LICENSE)

## Procedure bindings

Saving procedure checks upgrades legacy paths that resolve uniquely and stores
their object references in a **Procedure Scene Bindings** object in the profiled
scene. Keep that object in the scene. If the scene already has unsaved changes,
save it to persist the binding table. Older profiles continue to resolve
unbound entries by path. If a legacy path is ambiguous, select the intended
scene target explicitly. Bound paths are readable labels and can be edited
without changing the binding.

For a spawned object, use the same key in the profile and in the spawning code.
For example, set the target binding ID to `runtime:door` and call the following
after the instance enters the profiled scene:

```csharp
var registration = ProcedureSceneBindings.RegisterSpawned("door", door);
```

Keep the returned registration for the object's active lifetime. Dispose it
before pooling, replacing, or moving the instance to a different scene. Give
simultaneously tracked objects different keys. Register each participating
object before it emits a tracked event. If the spawned object also emits the
trigger, set the trigger binding ID to `runtime:door` and the trigger member to
the UnityEvent field's fully qualified declaring type and field name, such as
`Example.DoorSignals.Opened`.
