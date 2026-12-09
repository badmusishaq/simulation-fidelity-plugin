using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    internal sealed class AndroidEmulatorBenchmark
    {
        private readonly string adb;
        private readonly string emulator;

        private AndroidEmulatorBenchmark(string sdk)
        {
            string extension = Application.platform == RuntimePlatform.WindowsEditor ? ".exe" : "";
            adb = Path.Combine(sdk, "platform-tools", "adb" + extension);
            emulator = Path.Combine(sdk, "emulator", "emulator" + extension);
        }

        internal static AndroidEmulatorBenchmark Find()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string unitySdk = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK");
            var candidates = new[] { Environment.GetEnvironmentVariable("ANDROID_HOME"), Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
                Path.Combine(local, "Android", "Sdk"), Path.Combine(home, "Library", "Android", "sdk"),
                Path.Combine(home, "Android", "Sdk"), unitySdk }
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => new AndroidEmulatorBenchmark(path)).Where(candidate => File.Exists(candidate.adb)).ToArray();
            return candidates.FirstOrDefault(candidate => File.Exists(candidate.emulator)) ?? candidates.FirstOrDefault() ??
                throw new InvalidOperationException("Install the official Android SDK Platform-Tools and Android Emulator.");
        }

        internal string EnsureRunning()
        {
            string serial = FindEmulator();
            if (serial == null)
            {
                if (!File.Exists(emulator))
                    throw new IOException("Android Emulator is unavailable. Install it in Android Studio and create a virtual device.");
                string[] devices = Lines(Run(emulator, "-list-avds", 15000))
                    .Where(name => Regex.IsMatch(name, @"^[A-Za-z0-9_.-]+$")).ToArray();
                if (devices.Length != 1)
                    throw new IOException("Create one Android Virtual Device, or start the emulator you want to use in Android Studio.");
                using var started = Process.Start(new ProcessStartInfo(emulator, "-avd " + devices[0] + " -no-snapshot-save")
                    { UseShellExecute = false, CreateNoWindow = true });
                if (started == null)
                    throw new IOException("Android Emulator did not start.");
            }

            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromMinutes(4))
            {
                serial ??= FindEmulator();
                if (serial != null)
                {
                    string ready = Run(adb, $"-s {serial} shell getprop sys.boot_completed", 12000, tolerateFailure: true);
                    if (ready.Trim() == "1")
                        return serial;
                }
                Thread.Sleep(1500);
            }
            throw new TimeoutException("The Android emulator did not finish booting within four minutes.");
        }

        internal string FindPhone()
        {
            var devices = Lines(Run(adb, "-d get-state", 15000, tolerateFailure: true));
            if (!devices.Contains("device"))
                throw new IOException("Connect one physical Android phone, unlock it and authorize USB debugging, or run the emulator option.");
            string serial = Run(adb, "-d get-serialno", 15000).Trim();
            if (!Regex.IsMatch(serial, @"^[A-Za-z0-9._-]+$") || serial.StartsWith("emulator-", StringComparison.Ordinal))
                throw new IOException("ADB did not return a usable physical phone serial.");
            CheckPhoneUnlocked($"-s {serial}");
            return serial;
        }

        private void CheckPhoneUnlocked(string selector)
        {
            Run(adb, $"{selector} shell input keyevent KEYCODE_WAKEUP", 12000, tolerateFailure: true);
            string window = Run(adb, $"{selector} shell dumpsys window", 12000, tolerateFailure: true);
            if (window.Contains("isKeyguardShowing=true"))
                throw new IOException("Unlock the connected phone and rerun the Android test.");
        }

        internal string DeployAndRead(string serial, string apk, string identifier, string token, bool physical = false)
            => Deploy(serial, apk, identifier, token, physical)(0, 0);

        internal Func<int, int, string> Deploy(string serial, string apk, string identifier, string token, bool physical)
        {
            if (!(physical ? Regex.IsMatch(serial, @"^[A-Za-z0-9._-]+$") &&
                    !serial.StartsWith("emulator-", StringComparison.Ordinal) : Regex.IsMatch(serial, @"^emulator-\d+$")) ||
                !Regex.IsMatch(identifier, @"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)+$") ||
                !Regex.IsMatch(token, @"^[a-f0-9]{32}$"))
                throw new IOException("The emulator, application ID, or capture token is invalid.");
            string selector = $"-s {serial}";
            try { Run(adb, $"{selector} install -r \"{apk}\"", 180000); }
            catch (IOException error) when (physical && error.Message.Contains("INSTALL_FAILED_USER_RESTRICTED"))
            {
                throw new IOException("The phone denied the test APK install. Unlock it and approve the device manufacturer's USB install prompt.", error);
            }
            string activity = Lines(Run(adb,
                $"{selector} shell cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER {identifier}", 15000))
                .LastOrDefault(line => Regex.IsMatch(line, @"^[A-Za-z0-9_.$]+/[A-Za-z0-9_.$]+$"));
            if (activity == null || !activity.StartsWith(identifier + "/", StringComparison.Ordinal))
                throw new IOException("The installed APK has no launchable activity.");
            if (physical)
            {
                CheckPhoneUnlocked(selector);
                return (attempt, scale) =>
                {
                    CheckPhoneUnlocked(selector);
                    return ReadStartupCapture(selector, identifier, token, activity, true, attempt, scale);
                };
            }
            return (attempt, scale) => CaptureEmulator();

            string CaptureEmulator()
            {
            string immersiveSetting = Run(adb, $"-s {serial} shell settings --user current get secure immersive_mode_confirmations",
                12000, tolerateFailure: true).Trim();
            bool suppressTutorial = immersiveSetting == "null";
            try
            {
                Run(adb, $"-s {serial} shell input keyevent KEYCODE_WAKEUP", 12000, tolerateFailure: true);
                Run(adb, $"-s {serial} shell wm dismiss-keyguard", 12000, tolerateFailure: true);
                if (suppressTutorial)
                    Run(adb, $"-s {serial} shell settings --user current put secure immersive_mode_confirmations confirmed", 12000);
                return ReadStartupCapture(selector, identifier, token, activity, false);
            }
            finally
            {
                if (suppressTutorial)
                    Run(adb, $"-s {serial} shell settings --user current delete secure immersive_mode_confirmations",
                        12000, tolerateFailure: true);
            }
            }
        }

        internal string ReadCurrentGameplayCapture(string serial, string identifier, string token)
        {
            string file = $"/sdcard/Android/data/{identifier}/files/xfam-device-performance-{token}.json";
            string result = Run(adb, $"-s {serial} exec-out cat {file}", 12000, tolerateFailure: true).Trim();
            if (!result.StartsWith("{", StringComparison.Ordinal))
                result = Run(adb, $"-s {serial} exec-out run-as {identifier} cat {file}", 12000, tolerateFailure: true).Trim();
            return result;
        }

        private string ReadStartupCapture(string selector, string identifier, string token, string activity, bool physical,
            int attempt = 0, int scale = 0)
        {
            string suffix = attempt > 0 ? $"-{attempt}" : "";
            string arguments = attempt > 0 ? $" --ei xfam_scale_attempt {attempt} --ei xfam_scale_percent {scale}" : "";
            Launch();
            string file = $"/sdcard/Android/data/{identifier}/files/xfam-device-performance-{token}{suffix}.json";
            var clock = Stopwatch.StartNew();
            var startupClock = Stopwatch.StartNew();
            bool retriedWithOpenGl = false;
            while (clock.Elapsed < TimeSpan.FromMinutes(6))
            {
                string result = Run(adb, $"{selector} exec-out cat {file}", 12000, tolerateFailure: true).Trim();
                if (!result.StartsWith("{", StringComparison.Ordinal))
                    result = Run(adb, $"{selector} exec-out run-as {identifier} cat {file}", 12000, tolerateFailure: true).Trim();
                if (result.StartsWith("{", StringComparison.Ordinal) && result.EndsWith("}", StringComparison.Ordinal))
                    return result;
                if (startupClock.Elapsed > TimeSpan.FromSeconds(12) &&
                    string.IsNullOrWhiteSpace(Run(adb, $"{selector} shell pidof {identifier}", 12000, tolerateFailure: true)))
                {
                    if (physical)
                        throw new IOException("The phone player exited before completing its capture. Check Android logcat.");
                    if (retriedWithOpenGl)
                        throw new IOException("The Android player exited before capture, including after retrying with OpenGL ES. Check Android logcat.");
                    retriedWithOpenGl = true;
                    Launch(" --es unity -force-gles30");
                    startupClock.Restart();
                }
                Thread.Sleep(1000);
            }
            throw new TimeoutException("The Android player did not produce an XFAM capture. Keep the test activity in the foreground and verify that the scene can start directly.");

            void Launch(string extra = "") => Run(adb, $"{selector} shell am start -W -S -n {activity}{arguments}{extra}", 30000);
        }

        private string FindEmulator()
        {
            string[] devices = Lines(Run(adb, "devices", 15000))
                .Select(line => line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                .Where(parts => parts.Length >= 2 && Regex.IsMatch(parts[0], @"^emulator-\d+$") &&
                    (parts[1] == "device" || parts[1] == "offline"))
                .Select(parts => parts[0]).ToArray();
            if (devices.Length > 1)
                throw new IOException("More than one Android emulator is running. Leave only the emulator you want to benchmark running.");
            return devices.FirstOrDefault();
        }

        private static string[] Lines(string text) => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()).ToArray();

        private static string Run(string program, string arguments, int timeout, bool tolerateFailure = false)
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }) ?? throw new IOException("Unable to start " + Path.GetFileName(program));
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                process.Kill();
                throw new TimeoutException(Path.GetFileName(program) + " timed out.");
            }
            if (process.ExitCode != 0 && !tolerateFailure)
                throw new IOException(Path.GetFileName(program) + ": " + (error.Result + " " + output.Result).Trim());
            return process.ExitCode == 0 ? output.Result : "";
        }
    }
}
