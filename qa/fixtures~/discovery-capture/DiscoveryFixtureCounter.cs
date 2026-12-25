using UnityEngine;

public sealed class DiscoveryFixtureCounter : MonoBehaviour
{
    public int count;
    public void Advance() { count++; }
}
