#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace SimulationFidelity
{
    // Physics callbacks define membership, rather than render-frame penetration polling.
    public sealed class ProcedureApproachObserver3D : MonoBehaviour
    {
        internal Transform actor;
        internal Rigidbody actorBody;
        private readonly HashSet<Collider> contacts = new HashSet<Collider>();
        internal void Initialize(Collider[] actors, Collider[] triggers)
        {
            foreach (var trigger in triggers)
                foreach (var body in actors)
                    if (Belongs(body) && trigger.enabled && trigger.gameObject.activeInHierarchy &&
                        !Physics.GetIgnoreLayerCollision(trigger.gameObject.layer, body.gameObject.layer) && !Physics.GetIgnoreCollision(trigger, body) &&
                        Physics.ComputePenetration(trigger, trigger.transform.position, trigger.transform.rotation,
                            body, body.transform.position, body.transform.rotation, out _, out _)) contacts.Add(body);
        }
        private bool Belongs(Collider other) => other != null && other.enabled && other.gameObject.activeInHierarchy &&
            !other.isTrigger && (other.transform == actor || other.transform.IsChildOf(actor)) &&
            (other.attachedRigidbody == null || other.attachedRigidbody == actorBody);
        private void OnTriggerEnter(Collider other) { if (Belongs(other)) contacts.Add(other); }
        private void OnTriggerStay(Collider other) { if (Belongs(other)) contacts.Add(other); }
        private void OnTriggerExit(Collider other) { contacts.Remove(other); }
        internal bool Inside
        {
            get
            {
                contacts.RemoveWhere(other => !Belongs(other));
                return contacts.Count > 0 && isActiveAndEnabled;
            }
        }
    }
}
#endif
