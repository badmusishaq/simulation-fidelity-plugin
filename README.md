# simulation-fidelity-plugin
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
