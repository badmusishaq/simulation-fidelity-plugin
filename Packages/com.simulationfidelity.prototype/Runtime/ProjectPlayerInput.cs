using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace SimulationFidelity
{
    public enum MovementAxis { GroundXZ, VerticalUp, VerticalDown, HorizontalX, AnyDirection, Forward, Backward, Left, Right }
    public enum ReplayBackend { WindowsKeyboard, InputSystem, WindowsMouse, Unavailable }
    public enum MobileInputRequirement { Touch, TouchOrController, AnyConfiguredInput }
    public enum InteractionTargetKind { Default, Touch, TouchOrController, Controller, XRController }
    public enum ReplayExpectation { Movement, InputDelivery, Rotation }
    public enum InteractionResponsePhase { Press, Release, Hold }

    [Serializable]
    public sealed class MovementReplay
    {
        public string name;
        [Tooltip("Hierarchy path of the object expected to move when this input is replayed.")]
        public string targetPath;
        public ReplayExpectation expectation;
        public MovementAxis measure = MovementAxis.GroundXZ;
        public ReplayBackend backend;
        [HideInInspector] public string legacyAxis;
        [Tooltip("A keyboard key such as W, Space or LeftArrow, or an Input System path such as <Gamepad>/buttonSouth.")]
        public string input = "W";
        [Tooltip("Scalar controls use X. Stick controls use both X and Y.")]
        public Vector2 controlValue = Vector2.right;
        [Tooltip("Normalized screen position for a virtual touchscreen tap.")]
        public Vector2 touchPosition = new Vector2(.5f, .5f);
        [Tooltip("Maximum hold duration. Releases early when the movement threshold is reached.")]
        [Min(0.05f)] public float holdSeconds = 0.75f;
        [Min(0.001f)] public float minimumDistance = 0.25f;
        [Min(1)] public float maximumResponseMilliseconds = 250;
        public InteractionResponsePhase responsePhase;
        [Tooltip("For an impulse, observe motion after key release until the displacement threshold or response deadline.")]
        public bool impulseResponse;
        [Tooltip("Discovered or editable state changes required in addition to motion. Missing evidence cannot receive response credit.")]
        public InteractionStateRequirement[] responseStates=Array.Empty<InteractionStateRequirement>();
        [Tooltip("Provisional reject deadline, in milliseconds. Must exceed the full-credit response budget.")]
        [Min(1)] public float responseDeadlineMilliseconds = 1000;
        [Tooltip("Intentional held duration before observing the continuing response; excluded from response delay.")]
        [Min(0.05f)] public float requiredHoldSeconds = .25f;
        [Tooltip("Movement speed threshold for continuing/stopped response, in scene units per second. Editable expectation, not an inferred physical standard.")]
        [Min(.001f)] public float responseSpeedThreshold = .02f;
        public bool ValidResponseTiming => InteractionTimingEvidence.Finite(maximumResponseMilliseconds) && maximumResponseMilliseconds>0 &&
            InteractionTimingEvidence.Finite(responseDeadlineMilliseconds) && responseDeadlineMilliseconds>maximumResponseMilliseconds &&
            InteractionTimingEvidence.Finite(requiredHoldSeconds) && requiredHoldSeconds>0 &&
            InteractionTimingEvidence.Finite(responseSpeedThreshold) && responseSpeedThreshold>0;

#if UNITY_EDITOR
        public bool HasSupportedInputSyntax
        {
            get
            {
                switch (backend)
                {
                    case ReplayBackend.WindowsKeyboard: return ProjectReplayKeyboard.TryVirtualKey(input, out _);
                    case ReplayBackend.WindowsMouse: return ProjectReplayMouse.IsSupported(input);
                    case ReplayBackend.Unavailable: return expectation == ReplayExpectation.InputDelivery && !string.IsNullOrWhiteSpace(input);
                    default: return !string.IsNullOrWhiteSpace(input) && input.StartsWith("<", StringComparison.Ordinal) &&
                        input.IndexOf('>') > 1 && input.LastIndexOf('/') > input.IndexOf('>');
                }
            }
        }

        public string BindingIdentity => BaseBindingIdentity + (responsePhase==InteractionResponsePhase.Press ? "" : "|"+responsePhase);
        private string BaseBindingIdentity =>
            backend == ReplayBackend.WindowsKeyboard && ProjectReplayKeyboard.TryVirtualKey(input, out byte code)
                ? $"keyboard|{targetPath}|{code}"
                : FormattableString.Invariant($"{(backend == ReplayBackend.InputSystem ? "device" : backend.ToString())}|{targetPath}|{input}|{controlValue.x:R}|{controlValue.y:R}");

#endif
        internal bool IsTouch => backend == ReplayBackend.InputSystem && HasLayout("Touchscreen");
        internal bool IsController => backend == ReplayBackend.InputSystem && (HasLayout("Gamepad") || HasLayout("Joystick") ||
            HasLayout("XInputController") || HasLayout("DualShockGamepad") || HasLayout("DualSenseGamepad"));
        internal bool IsXRController => backend == ReplayBackend.InputSystem && (HasLayout("XRController") ||
            HasLayout("OculusTouchController") || HasLayout("ValveIndexController") || HasLayout("ViveController"));
        internal bool IsDesktopOnly => backend == ReplayBackend.WindowsKeyboard || backend == ReplayBackend.WindowsMouse ||
            (backend == ReplayBackend.InputSystem && (HasLayout("Keyboard") || HasLayout("Mouse")));
        public string ActionRoute => $"{targetPath} · {expectation}" +
            (expectation == ReplayExpectation.Movement ? $" · {measure}" : "");
        public string GameplayRoute => ActionRoute +
            (responsePhase==InteractionResponsePhase.Press ? "" : " · "+responsePhase);

        private bool HasLayout(string layout) => input != null && input.StartsWith($"<{layout}>", StringComparison.OrdinalIgnoreCase);

        internal float Displacement(Vector3 delta, Quaternion initialRotation)
        {
            switch (measure)
            {
                case MovementAxis.VerticalUp: return delta.y;
                case MovementAxis.VerticalDown: return -delta.y;
                case MovementAxis.HorizontalX: return Mathf.Abs(delta.x);
                case MovementAxis.AnyDirection: return delta.magnitude;
                case MovementAxis.Forward: return Along(delta, initialRotation * Vector3.forward);
                case MovementAxis.Backward: return Along(delta, initialRotation * Vector3.back);
                case MovementAxis.Left: return Along(delta, initialRotation * Vector3.left);
                case MovementAxis.Right: return Along(delta, initialRotation * Vector3.right);
                default: return new Vector2(delta.x, delta.z).magnitude;
            }
        }

        private static float Along(Vector3 delta, Vector3 direction) =>
            Vector3.Dot(delta, Vector3.ProjectOnPlane(direction, Vector3.up).normalized);
    }

    internal sealed class ProjectReplayDevice : IDisposable
    {
        private InputDevice device;
        private InputControl control;
        private Vector2 touchLocation;

        internal bool TryPress(string path, Vector2 value, Vector2 touchPosition, out string reason)
        {
            reason = null;
            try
            {
                if (!path.StartsWith("<", StringComparison.Ordinal) || path.IndexOf('>') < 2)
                    throw new ArgumentException("Use a concrete binding path such as <Gamepad>/buttonSouth.");
                int layoutEnd = path.IndexOf('>');
                device = InputSystem.AddDevice(path.Substring(1, layoutEnd - 1));
                if (path[layoutEnd + 1] == '{')
                {
                    int usageEnd = path.IndexOf('}', layoutEnd + 2);
                    InputSystem.SetDeviceUsage(device, path.Substring(layoutEnd + 2, usageEnd - layoutEnd - 2));
                }
                int slash = path.IndexOf('/', layoutEnd);
                control = device.TryGetChildControl(path.Substring(slash + 1));
                if (device is Touchscreen && control != null)
                {
                    touchLocation = new Vector2(Mathf.Clamp01(touchPosition.x) * Screen.width,
                        Mathf.Clamp01(touchPosition.y) * Screen.height);
                    InputSystem.QueueStateEvent(device, new TouchState
                    {
                        touchId = 1,
                        phase = UnityEngine.InputSystem.TouchPhase.Began,
                        position = touchLocation
                    });
                    return true;
                }
                using (StateEvent.From(device, out var eventPtr))
                {
                    if (control is AxisControl axis)
                        axis.WriteValueIntoEvent(value.x, eventPtr);
                    else if (control is Vector2Control vector)
                        vector.WriteValueIntoEvent(value, eventPtr);
                    else
                        throw new ArgumentException("Replay supports buttons, scalar axes, and two-axis sticks.");
                    InputSystem.QueueEvent(eventPtr);
                }
                return true;
            }
            catch (Exception exception)
            {
                Dispose();
                reason = exception.Message;
                return false;
            }
        }

        internal void EndTouch()
        {
            if (device is Touchscreen)
                InputSystem.QueueStateEvent(device, new TouchState
                    { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = touchLocation });
        }

        public void Dispose()
        {
            if (device != null && device.added)
                InputSystem.RemoveDevice(device);
            device = null;
            control = null;
        }

        internal bool Observe() => (device is Touchscreen screen && screen.primaryTouch.press.isPressed) ||
            (control is AxisControl axis && Mathf.Abs(axis.ReadValue()) > 0.001f) ||
            (control is Vector2Control vector && vector.ReadValue().sqrMagnitude > 0.000001f);
    }

    [Serializable]
    public sealed class PlayerInputObservation
    {
        public string label, detail, status, route, actionRoute;
        public int unexercisedAttempts;
        public int observedInputEdges;
        public InteractionTimingEvidence[] responseTimings = new InteractionTimingEvidence[0];
        public string ReportDetail => (status=="pass" || status=="fail") && (detail??"").StartsWith("Supported but untested",StringComparison.Ordinal)
            ? "A scored verdict was recorded earlier; a later unexercised context overwrote this legacy description. Original measurements are unchanged. Latest context: "+detail : detail + InteractionTimingEvidence.Summary(responseTimings);
        public float score;

        internal static IEnumerator Measure(UnityEngine.SceneManagement.Scene scene, MovementReplay replay,
            Action<PlayerInputObservation> completed,Func<bool> focused=null)
        {
            focused??=()=>Application.isFocused;
            var result = new PlayerInputObservation
            {
                label = $"{replay.name} · {replay.targetPath} · {replay.input}",route=replay.GameplayRoute,actionRoute=replay.ActionRoute,status = "untested"
            };
            if(replay.responsePhase!=InteractionResponsePhase.Press)
            {result.detail="Release and hold response checks require tester-led observation; input replay alone does not verify these phases.";completed(result);yield break;}
            var item = VisualOutputCapture.FindUnique(scene, replay.targetPath);
            if (item == null || !item.activeInHierarchy)
            {
                result.detail = "Gameplay target is missing, ambiguous or inactive.";
                completed(result);
                yield break;
            }
            Vector3 origin = item.transform.position;
            Quaternion rotation = item.transform.rotation;
            double start = Time.realtimeSinceStartupAsDouble;
            float baseline = 0;
            int quietAttempts = 0;
            do
            {
            origin = item.transform.position; rotation = item.transform.rotation; start = Time.realtimeSinceStartupAsDouble; baseline = 0;
            do
            {
                yield return null;
                if (item == null || !focused())
                {
                    result.detail = "The target disappeared or the player lost focus.";
                    completed(result);
                    yield break;
                }
                baseline = Mathf.Max(baseline, ObserveChange(item.transform, replay, origin, rotation));
            } while (Time.realtimeSinceStartupAsDouble - start < replay.holdSeconds);
            } while (!InteractionResponseScore.StableBaseline(baseline, replay.minimumDistance) && ++quietAttempts < 3);
            if (!InteractionResponseScore.StableBaseline(baseline, replay.minimumDistance))
            {
                result.detail = $"Target changed without input ({baseline:F3}); the response cannot be attributed to replay.";
                completed(result);
                yield break;
            }
            using var device = new ProjectReplayDevice();
            var attribution=new InteractionStateEvidence(scene,replay);
            origin=item.transform.position;rotation=item.transform.rotation;start=Time.realtimeSinceStartupAsDouble;
            if (!device.TryPress(replay.input, replay.controlValue, replay.touchPosition, out string reason))
            {
                result.detail = reason;
                completed(result);
                yield break;
            }
            float peak = 0;
            double latency = double.PositiveInfinity;
            bool delivered = false, released = false;
            do
            {
                yield return null;
                if (item == null || !focused())
                {
                    result.detail = "The target disappeared or the player lost focus.";
                    completed(result);
                    yield break;
                }
                double elapsed = Time.realtimeSinceStartupAsDouble - start;
                delivered |= device.Observe();
                attribution.Sample();
                float change = Mathf.Max(0, ObserveChange(item.transform, replay, origin, rotation) - baseline);
                peak = Mathf.Max(peak, change);
                if (delivered && change >= Mathf.Min(.005f, replay.minimumDistance) && double.IsPositiveInfinity(latency))
                    latency = elapsed * 1000;
                if (replay.IsTouch && !released && elapsed >= Mathf.Min(.08f, replay.holdSeconds * .5f))
                {
                    device.EndTouch();
                    released = true;
                    continue;
                }
                if (delivered && peak >= replay.minimumDistance && attribution.Verified && (!replay.IsTouch || released))
                    break;
            } while (Time.realtimeSinceStartupAsDouble - start < Mathf.Max(replay.holdSeconds, replay.IsTouch ? .12f : 0));

            latency=attribution.ResponseLatency(start,latency);
            result.status = InteractionResponseScore.Evaluate(replay, true, delivered, baseline, peak, latency, out result.score);
            result.detail = $"Unity {(delivered?"observed":"did not observe")} input. Peak response {peak:F3}/{replay.minimumDistance:F3}; " +
                    (double.IsInfinity(latency) ? "no verified required response onset." : $"engine-observed, frame-sampled required response onset estimate {latency:F1} ms; not physical input-to-display latency.");
            result.detail+=" "+attribution.Apply(ref result.status,ref result.score);
            completed(result);
        }

        private static float ObserveChange(Transform item, MovementReplay replay, Vector3 origin, Quaternion initialRotation) =>
            replay.expectation == ReplayExpectation.Rotation ? Quaternion.Angle(initialRotation, item.rotation) :
                replay.Displacement(item.position - origin, initialRotation);
    }
}
