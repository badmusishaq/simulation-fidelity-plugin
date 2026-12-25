using UnityEngine;

public sealed class DiscoveryFixtureState : MonoBehaviour
{
    public bool ready;
    public void Activate() { ready = true; }
}
