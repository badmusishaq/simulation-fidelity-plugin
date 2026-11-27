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

        internal static GameObject Find(string path) => VisualOutputCapture.FindUnique(SceneManager.GetActiveScene(), path);

        internal IEnumerator MeasureProcedure(ScoredCheck result, Action<string> progress)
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
            int announced = -1;
            while (Time.realtimeSinceStartupAsDouble - start < milestoneTimeoutSeconds)
            {
                if (passed != announced)
                {
                    announced = passed;
                    progress($"Procedural {passed + 1}/{milestones.Length} · waiting for {milestones[passed]} to activate");
                }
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
            result.observations = new ReportObservation[milestones.Length];
            for (int i = 0; i < milestones.Length; i++)
            {
                string evidence;
                string status;
                if (i < passed)
                {
                    evidence = $"Activated at {observedAt[i] - start:F2} s in the expected order.";
                    status = "pass";
                }
                else if (i == passed)
                {
                    evidence = double.IsPositiveInfinity(observedAt[i]) ? "Did not activate before the deadline." :
                        "Activated before the preceding milestone.";
                    status = "fail";
                }
                else
                {
                    evidence = "Order unverified after the preceding failure.";
                    status = "untested";
                }
                result.observations[i] = new ReportObservation($"{milestones[i]} · {evidence}", status);
            }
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
            return IsEditorForeground() &&
                UnityEditor.EditorWindow.focusedWindow?.GetType().FullName == "UnityEditor.GameView";
        }

        internal bool IsEditorForeground()
        {
#if UNITY_EDITOR_WIN
            GetWindowThreadProcessId(GetForegroundWindow(), out uint process);
            return process == GetCurrentProcessId();
#else
            return false;
#endif
        }

        internal bool Press(string key)
        {
#if UNITY_EDITOR_WIN
            if (!IsGameFocused() || !TryVirtualKey(key, out pressed)) return false;
            keybd_event(pressed, 0, KeyFlags(pressed), UIntPtr.Zero);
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
            else if (pressed >= 0x30 && pressed <= 0x39)
                held = UnityEngine.Input.GetKey((KeyCode)pressed);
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
                keybd_event(pressed, 0, KeyFlags(pressed) | 2, UIntPtr.Zero);
#endif
            pressed = 0;
        }

        private static uint KeyFlags(byte code) => code >= 0x21 && code <= 0x28 || code == 0xA3 || code == 0xA5 ? 1u : 0u;
    }

    internal sealed class ProjectReplayMouse
    {
#if UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential)]
        private struct CursorPoint { public int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct WindowBounds { public int left, top, right, bottom; }
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(CursorPoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out WindowBounds bounds);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
#endif
        private uint releaseFlag;
        private int button = -1;
        private string motion;
        private Vector3 initialPosition;

        internal static bool IsSupported(string input) => Button(input) >= 0 ||
            input == "mouse delta x" || input == "mouse delta y" || input == "mouse scroll";

        private static int Button(string input) =>
            input != null && input.StartsWith("mouse ", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(input.Substring(6), out int index) && index >= 0 && index <= 4 ? index : -1;

        internal bool Move(int x, int y)
        {
#if UNITY_EDITOR_WIN
            var game = UnityEditor.EditorWindow.focusedWindow;
            if (game?.GetType().FullName != "UnityEditor.GameView")
                return false;
            // Captured relative mouse input does not require a screen-space pointer over the view.
            if (Cursor.lockState != CursorLockMode.Locked && !PointerInGame(game))
            {
                Prepare();
                if (!PointerInGame(game))
                    return false;
            }
            mouse_event(1, x, y, 0, UIntPtr.Zero);
            return true;
#else
            return false;
#endif
        }

        internal void Prepare()
        {
#if UNITY_EDITOR_WIN
            var game = UnityEditor.EditorWindow.focusedWindow;
            if (game == null || PointerInGame(game))
                return;
            Vector2 center = game.position.center * UnityEditor.EditorGUIUtility.pixelsPerPoint;
            SetCursorPos(Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.y));
#endif
        }

        internal bool Press(string input)
        {
#if UNITY_EDITOR_WIN
            var game = UnityEditor.EditorWindow.focusedWindow;
            if (!PointerInGame(game))
            {
                Prepare();
                if (!PointerInGame(game))
                    return false;
            }
            button = Button(input);
            if (button >= 0)
            {
                var flags = button == 0 ? (2u, 4u) : button == 1 ? (8u, 16u) : button == 2 ? (32u, 64u) : (128u, 256u);
                releaseFlag = flags.Item2;
                mouse_event(flags.Item1, 0, 0, button >= 3 ? button - 2 : 0, UIntPtr.Zero);
                return true;
            }
            motion = input;
#if ENABLE_LEGACY_INPUT_MANAGER
            initialPosition = UnityEngine.Input.mousePosition;
#endif
            if (input == "mouse scroll")
                mouse_event(0x0800, 0, 0, 120, UIntPtr.Zero);
            else
                mouse_event(1, input == "mouse delta x" ? 24 : 0, input == "mouse delta y" ? -24 : 0, 0, UIntPtr.Zero);
            return true;
#else
            return false;
#endif
        }

#if UNITY_EDITOR_WIN
        private static bool PointerInGame(UnityEditor.EditorWindow game)
        {
            if (game == null || !GetCursorPos(out var point))
                return false;
            var hit = GetAncestor(WindowFromPoint(point), 2);
            if (hit == IntPtr.Zero || !GetWindowRect(hit, out var window))
                return false;
            GetWindowThreadProcessId(hit, out uint process);
            if (process != GetCurrentProcessId())
                return false;
            float scale = UnityEditor.EditorGUIUtility.pixelsPerPoint;
            Rect bounds = game.position;
            bounds.yMin += 40;
            const int edgeTolerance = 8;
            return bounds.Contains(new Vector2(point.x / scale, point.y / scale)) &&
                window.left <= bounds.xMin * scale + edgeTolerance && window.top <= bounds.yMin * scale + edgeTolerance &&
                window.right >= bounds.xMax * scale - edgeTolerance && window.bottom >= bounds.yMax * scale - edgeTolerance;
        }
#endif

        internal bool TryObserve(string legacyAxis, out bool observed)
        {
            observed = false;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (button >= 0)
                observed = UnityEngine.Input.GetMouseButton(button);
            else if (motion == "mouse scroll")
                observed = UnityEngine.Input.mouseScrollDelta.sqrMagnitude > 0;
            else if (!string.IsNullOrEmpty(legacyAxis))
                observed = Mathf.Abs(UnityEngine.Input.GetAxisRaw(legacyAxis)) > 0.001f;
            else if (motion == "mouse delta x" || motion == "mouse delta y")
                observed = (UnityEngine.Input.mousePosition - initialPosition).sqrMagnitude > 0.001f;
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
            if (releaseFlag != 0)
                mouse_event(releaseFlag, 0, 0, button >= 3 ? button - 2 : 0, UIntPtr.Zero);
#endif
            releaseFlag = 0;
            button = -1;
            motion = null;
        }
    }
}
#endif
