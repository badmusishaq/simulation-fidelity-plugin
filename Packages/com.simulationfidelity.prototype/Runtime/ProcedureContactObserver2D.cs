#if UNITY_EDITOR
using System;
using UnityEngine;

namespace SimulationFidelity
{
    // Transient capture instrumentation. Never saved to the user's scene.
    public sealed class ProcedureContactObserver2D : MonoBehaviour
    {
        internal Action<Collider2D> entered;
        private void OnTriggerEnter2D(Collider2D other) => entered?.Invoke(other);
    }
}
#endif
