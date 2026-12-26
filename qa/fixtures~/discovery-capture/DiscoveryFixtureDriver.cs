using System;
using System.Collections;
using System.IO;
using System.Reflection;
using SimulationFidelity;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

public sealed class DiscoveryFixtureDriver : MonoBehaviour
{
    public DiscoveryFixtureRelay relay;
    public DiscoveryFixtureCounter counter;

#if DEVELOPMENT_BUILD && !UNITY_EDITOR
    private Gamepad pad;

    private void Update()
    {
        // Respond through the game's normal update loop, independently of XFAM's observer.
        if (pad != null && pad.buttonSouth.wasPressedThisFrame)
            transform.Translate(Vector3.right);
    }

    private IEnumerator Start()
    {
        yield return null;
        var capture = FindObjectOfType<DeviceProcedureCapture>();
        if (capture == null) throw new InvalidOperationException("The prepared player capture did not initialize.");

        relay.activated.Invoke();
        counter.Advance();

        // Drive the same finish handler as the player control after companion capture completes.
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var ready = (Func<bool>)typeof(DeviceProcedureCapture).GetField("ready", instance).GetValue(capture);
        double deadline = Time.realtimeSinceStartupAsDouble + 120;
        while (!ready() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
        if (!ready()) throw new TimeoutException("Companion measurements did not complete.");
        pad = InputSystem.AddDevice<Gamepad>();
        yield return new WaitForSecondsRealtime(.5f);
        InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
        yield return new WaitForSecondsRealtime(.2f);
        InputSystem.QueueStateEvent(pad, new GamepadState());
        yield return new WaitForSecondsRealtime(.2f);
        InputSystem.RemoveDevice(pad);
        pad = null;
        typeof(DeviceProcedureCapture).GetMethod("Finish", instance).Invoke(capture, null);

        var settings = Resources.Load<DevicePerformanceSettings>(DevicePerformanceSettings.ResourceName);
        string path = Path.Combine(Application.persistentDataPath, $"xfam-device-performance-{settings.captureToken}.json");
        var packet = JsonUtility.FromJson<DevicePerformanceCapture.Report>(File.ReadAllText(path));
        if (string.IsNullOrEmpty(packet.gameplayProcedure?.capturedUtc))
            throw new InvalidOperationException("The player did not write completed gameplay evidence.");
        Application.Quit(0);
    }
#endif
}
