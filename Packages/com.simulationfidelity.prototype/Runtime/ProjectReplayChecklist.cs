#if UNITY_EDITOR
using System;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class ProjectReplayChecklist
    {
        [HideInInspector]
        public string graphicPath;
        [Tooltip("Root-to-object hierarchy paths of Canvas graphics to check.")]
        public string[] graphicPaths = Array.Empty<string>();
        [Tooltip("Root-to-object hierarchy paths that must become active in order.")]
        public string[] milestones = Array.Empty<string>();
        [Min(0.1f)] public float milestoneTimeoutSeconds = 30;
        [HideInInspector]
        public string movementPath;
        [HideInInspector]
        public string replayKey = "W";
        [HideInInspector] public float holdSeconds = 0.75f;
        [HideInInspector] public float minimumDistance = 0.25f;
        [HideInInspector] public float maximumResponseMilliseconds = 250;
        public MovementReplay[] interactionChecks = Array.Empty<MovementReplay>();

        public string[] Graphics => graphicPaths?.Length > 0 || string.IsNullOrWhiteSpace(graphicPath)
            ? graphicPaths ?? Array.Empty<string>() : new[] { graphicPath };

        public MovementReplay[] Interactions => interactionChecks?.Length > 0 || string.IsNullOrEmpty(movementPath)
            ? interactionChecks ?? Array.Empty<MovementReplay>() : new[] { new MovementReplay {
                targetPath = movementPath, input = replayKey, holdSeconds = holdSeconds,
                minimumDistance = minimumDistance, maximumResponseMilliseconds = maximumResponseMilliseconds } };

        public void Upgrade()
        {
            graphicPaths = Graphics;
            interactionChecks = Interactions;
            graphicPath = null;
            movementPath = null;
        }

        internal static GameObject Find(string path)
        {
            string[] parts = path.Split('/');
            GameObject match = null;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name != parts[0]) continue;
                if (match != null) return null;
                match = root;
            }
            for (int i = 1; i < parts.Length && match != null; i++)
            {
                GameObject child = null;
                foreach (Transform transform in match.transform)
                {
                    if (transform.name != parts[i]) continue;
                    if (child != null) return null;
                    child = transform.gameObject;
                }
                match = child;
            }
            return match;
        }

        internal IEnumerator MeasureProcedure(ScoredCheck result)
        {
            if (milestones == null || milestones.Length == 0)
            {
                result.observed = "No activation milestones configured.";
                yield break;
            }
            var observedAt = new double[milestones.Length];
            Array.Fill(observedAt, double.PositiveInfinity);
            double start = Time.realtimeSinceStartupAsDouble;
            int passed = 0;
            while (Time.realtimeSinceStartupAsDouble - start < milestoneTimeoutSeconds)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                for (int i = 0; i < milestones.Length; i++)
                {
                    if (double.IsPositiveInfinity(observedAt[i]) && Find(milestones[i]) is GameObject item && item.activeInHierarchy)
                        observedAt[i] = now;
                }
                while (passed < milestones.Length && !double.IsPositiveInfinity(observedAt[passed]) &&
                    (passed == 0 || observedAt[passed] >= observedAt[passed - 1]))
                    passed++;
                if (passed == milestones.Length || (passed > 0 && observedAt[passed] < observedAt[passed - 1]))
                    break;
                yield return null;
            }
            string next = passed == milestones.Length ? "" : $" Next expected milestone: {milestones[passed]}.";
            result.Record(passed == milestones.Length, (float)passed / milestones.Length,
                $"{passed}/{milestones.Length} milestones became active in order.{next}");
        }

        internal static bool GraphicVisible(string graphicPath, out string observation)
        {
            var item = Find(graphicPath);
            var renderer = item != null ? item.GetComponent<CanvasRenderer>() : null;
            var rect = item != null ? item.GetComponent<RectTransform>() : null;
            var canvas = item != null ? item.GetComponentInParent<Canvas>() : null;
            bool visible = false;
            if (renderer != null && rect != null && canvas != null && canvas.isActiveAndEnabled &&
                !renderer.cull && renderer.GetInheritedAlpha() * renderer.GetAlpha() > 0)
            {
                var corners = new Vector3[4];
                rect.GetWorldCorners(corners);
                var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? Camera.main;
                var bounds = new Bounds(RectTransformUtility.WorldToScreenPoint(camera, corners[0]), Vector3.zero);
                for (int i = 1; i < corners.Length; i++)
                    bounds.Encapsulate(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
                visible = item.activeInHierarchy && bounds.size.x > 0 && bounds.size.y > 0 &&
                    bounds.max.x > 0 && bounds.max.y > 0 && bounds.min.x < Screen.width && bounds.min.y < Screen.height;
            }
            observation = $"Canvas graphic {graphicPath}: {(visible ? "active and intersects the viewport" : "not visible by the Canvas check")}.";
            return visible;
        }
    }

    public enum MovementAxis { GroundXZ, VerticalUp, VerticalDown, HorizontalX, AnyDirection }
    public enum ReplayBackend { WindowsKeyboard, InputSystem }

    [Serializable]
    public sealed class MovementReplay
    {
        [Tooltip("Hierarchy path of the object expected to move when this input is replayed.")]
        public string targetPath;
        public MovementAxis measure = MovementAxis.GroundXZ;
        public ReplayBackend backend;
        [Tooltip("A keyboard key such as W, Space or LeftArrow, or an Input System path such as <Gamepad>/buttonSouth.")]
        public string input = "W";
        [Tooltip("Scalar controls use X. Stick controls use both X and Y.")]
        public Vector2 controlValue = Vector2.right;
        [Min(0.05f)] public float holdSeconds = 0.75f;
        [Min(0.001f)] public float minimumDistance = 0.25f;
        [Min(1)] public float maximumResponseMilliseconds = 250;

        public bool HasSupportedInputSyntax => backend == ReplayBackend.WindowsKeyboard
            ? ProjectReplayKeyboard.TryVirtualKey(input, out _)
            : !string.IsNullOrWhiteSpace(input) && input.StartsWith("<", StringComparison.Ordinal) &&
                input.IndexOf('>') > 1 && input.LastIndexOf('/') > input.IndexOf('>');

        internal float Displacement(Vector3 delta)
        {
            switch (measure)
            {
                case MovementAxis.VerticalUp: return delta.y;
                case MovementAxis.VerticalDown: return -delta.y;
                case MovementAxis.HorizontalX: return Mathf.Abs(delta.x);
                case MovementAxis.AnyDirection: return delta.magnitude;
                default: return new Vector2(delta.x, delta.z).magnitude;
            }
        }
    }

    internal sealed class ProjectReplayDevice : IDisposable
    {
        private InputDevice device;

        internal bool TryPress(string path, Vector2 value, out string reason)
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
                var control = device.TryGetChildControl(path.Substring(slash + 1));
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

        public void Dispose()
        {
            if (device != null && device.added)
                InputSystem.RemoveDevice(device);
            device = null;
        }
    }

    internal sealed class ProjectReplayKeyboard
    {
#if UNITY_EDITOR_WIN
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
#endif
        private byte pressed;

        internal bool IsGameFocused()
        {
#if UNITY_EDITOR_WIN
            GetWindowThreadProcessId(GetForegroundWindow(), out uint process);
            return process == GetCurrentProcessId() &&
                UnityEditor.EditorWindow.focusedWindow?.GetType().FullName == "UnityEditor.GameView";
#else
            return false;
#endif
        }

        internal bool Press(string key)
        {
#if UNITY_EDITOR_WIN
            if (!IsGameFocused() || !TryVirtualKey(key, out pressed)) return false;
            keybd_event(pressed, 0, 0, UIntPtr.Zero);
            return true;
#else
            return false;
#endif
        }

        public static bool TryVirtualKey(string key, out byte code)
        {
            code = 0;
            if (string.IsNullOrWhiteSpace(key)) return false;
            string value = key.Trim().ToUpperInvariant();
            if (value.Length == 1 && (value[0] >= 'A' && value[0] <= 'Z' || value[0] >= '0' && value[0] <= '9'))
                code = (byte)value[0];
            else
                switch (value)
                {
                    case "SPACE": case "SPACEBAR": code = 0x20; break;
                    case "LEFT": case "LEFTARROW": code = 0x25; break;
                    case "UP": case "UPARROW": code = 0x26; break;
                    case "RIGHT": case "RIGHTARROW": code = 0x27; break;
                    case "DOWN": case "DOWNARROW": code = 0x28; break;
                    case "ENTER": case "RETURN": code = 0x0D; break;
                    case "ESCAPE": code = 0x1B; break;
                    case "TAB": code = 0x09; break;
                    case "PAGE UP": case "PAGEUP": code = 0x21; break;
                    case "PAGE DOWN": case "PAGEDOWN": code = 0x22; break;
                    case "LEFT ALT": case "LEFTALT": code = 0xA4; break;
                    case "RIGHT ALT": case "RIGHTALT": code = 0xA5; break;
                    case "LEFT SHIFT": case "LEFTSHIFT": code = 0xA0; break;
                    case "RIGHT SHIFT": case "RIGHTSHIFT": code = 0xA1; break;
                    case "LEFT CTRL": case "LEFTCONTROL": code = 0xA2; break;
                    case "RIGHT CTRL": case "RIGHTCONTROL": code = 0xA3; break;
                }
            return code != 0;
        }

        internal bool TryObserveHeld(out bool held)
        {
            held = false;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (pressed >= 0x41 && pressed <= 0x5A)
                held = UnityEngine.Input.GetKey((KeyCode)(pressed + 32));
            else if (pressed == 0x20)
                held = UnityEngine.Input.GetKey(KeyCode.Space);
            else
                return false;
            return true;
#else
            return false;
#endif
        }

        internal void Release()
        {
#if UNITY_EDITOR_WIN
            if (pressed != 0)
                keybd_event(pressed, 0, 2, UIntPtr.Zero);
#endif
            pressed = 0;
        }
    }
}
#endif
