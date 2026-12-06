using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Microsoft.Win32;
using Piece_Launcher.Models;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using System.Runtime.CompilerServices;

namespace Piece_Launcher.Services.Impl
{
    public static class LauncherOptimizationService
    {
        private const string HelperServiceRegistryKey = "Piece Launcher Helper Service";
        private const ulong BytesPerGb = 1024UL * 1024UL * 1024UL;
        private static readonly ConditionalWeakTable<Animatable, Transitions> OriginalTransitions = new();

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MemoryStatusEx
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

        public static OptimizationLevel CurrentEffectiveLevel { get; private set; } = OptimizationLevel.Medium;

        public static int CurrentHatSpinnerFps => CurrentEffectiveLevel switch
        {
            OptimizationLevel.Maximum => 12,
            OptimizationLevel.High => 15,
            OptimizationLevel.Medium => 24,
            OptimizationLevel.Low => 36,
            _ => 48
        };

        public static OptimizationLevel DetermineAutomaticLevel()
        {
            try
            {
                var ramGb = GetTotalPhysicalMemoryGb();
                var cores = Environment.ProcessorCount;

                if (ramGb <= 4.5 || cores <= 2)
                    return OptimizationLevel.Maximum;
                if (ramGb <= 8.5 || cores <= 4)
                    return OptimizationLevel.High;
                if (ramGb <= 12.5)
                    return OptimizationLevel.Medium;
                if (ramGb <= 16.5)
                    return OptimizationLevel.Low;
                return OptimizationLevel.Light;
            }
            catch
            {
                return OptimizationLevel.Medium;
            }
        }

        public static int GetTotalPhysicalMemoryGb()
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    var status = new MemoryStatusEx
                    {
                        Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
                    };
                    if (GlobalMemoryStatusEx(ref status) && status.TotalPhysical > 0)
                    {
                        return Math.Max(1, (int)(status.TotalPhysical / BytesPerGb));
                    }
                }
                catch
                {
                    // Fall back to the GC-compatible memory value below.
                }
            }

            var gcAvailableBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            return Math.Max(1, (int)((ulong)gcAvailableBytes / BytesPerGb));
        }

        public static OptimizationLevel ResolveEffectiveLevel(LauncherConfig config)
        {
            return config.AutoOptimization
                ? DetermineAutomaticLevel()
                : config.OptimizationLevel;
        }

        public static void Apply(LauncherConfig config)
        {
            var effectiveLevel = ResolveEffectiveLevel(config);
            ApplyLevel(effectiveLevel);
        }

        public static void ApplyLevel(OptimizationLevel level)
        {
            CurrentEffectiveLevel = level;

            // Apply Motion & Animation Resource Tokens
            ApplyMotionTokens(level);

            // Manage Helper Service in Windows Startup
            ApplyHelperServiceStartupRegistration(level);

            // Ensure background resident helper service matches optimization level
            if (level != OptimizationLevel.Light)
            {
                StartHelperService();
            }
            else
            {
                StopHelperService();
            }

            // If High or Maximum, trigger garbage collection to reclaim memory
            if (level is OptimizationLevel.High or OptimizationLevel.Maximum)
            {
                try
                {
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                }
                catch
                {
                    // Ignore GC collection errors
                }
            }
        }

        private static void ApplyMotionTokens(OptimizationLevel level)
        {
            if (Application.Current is not { } app)
                return;

            void ApplyResources()
            {
            TimeSpan fast, press, baseDuration, slow, coverFade;
            double scale;

            switch (level)
            {
                case OptimizationLevel.Maximum:
                case OptimizationLevel.High:
                    fast = TimeSpan.Zero;
                    press = TimeSpan.Zero;
                    baseDuration = TimeSpan.Zero;
                    slow = TimeSpan.Zero;
                    coverFade = TimeSpan.Zero;
                    scale = 0.0;
                    break;

                case OptimizationLevel.Medium:
                    fast = TimeSpan.FromMilliseconds(40);
                    press = TimeSpan.FromMilliseconds(30);
                    baseDuration = TimeSpan.FromMilliseconds(80);
                    slow = TimeSpan.FromMilliseconds(120);
                    coverFade = TimeSpan.FromMilliseconds(200);
                    scale = 0.5;
                    break;

                case OptimizationLevel.Low:
                    fast = TimeSpan.FromMilliseconds(90);
                    press = TimeSpan.FromMilliseconds(60);
                    baseDuration = TimeSpan.FromMilliseconds(150);
                    slow = TimeSpan.FromMilliseconds(250);
                    coverFade = TimeSpan.FromMilliseconds(500);
                    scale = 0.85;
                    break;

                case OptimizationLevel.Light:
                default:
                    fast = TimeSpan.FromMilliseconds(120);
                    press = TimeSpan.FromMilliseconds(80);
                    baseDuration = TimeSpan.FromMilliseconds(200);
                    slow = TimeSpan.FromMilliseconds(350);
                    coverFade = TimeSpan.FromMilliseconds(800);
                    scale = 1.0;
                    break;
            }

            app.Resources["PieceMotionFast"] = fast;
            app.Resources["PieceMotionPress"] = press;
            app.Resources["PieceMotionBase"] = baseDuration;
            app.Resources["PieceMotionSlow"] = slow;
            app.Resources["PieceMotionCoverFade"] = coverFade;
            app.Resources["PieceMotionScale"] = scale;
            }

            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            {
                ApplyResources();
            }
            else
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(ApplyResources);
            }

            ApplyAnimationState(level is OptimizationLevel.High or OptimizationLevel.Maximum);
        }

        public static void ApplyAnimationState(OptimizationLevel level)
        {
            ApplyAnimationState(level is OptimizationLevel.High or OptimizationLevel.Maximum);
        }

        private static void ApplyAnimationState(bool disabled)
        {
            void ApplyToOpenWindows()
            {
                if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                    return;

                foreach (var window in desktop.Windows)
                {
                    if (disabled)
                        window.Classes.Add("piece-motion-disabled");
                    else
                        window.Classes.Remove("piece-motion-disabled");

                    DisableOrRestoreTransitions(window, disabled);
                }
            }

            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            {
                ApplyToOpenWindows();
            }
            else
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(ApplyToOpenWindows);
            }
        }

        private static void DisableOrRestoreTransitions(Avalonia.Controls.Control root, bool disabled)
        {
            DisableOrRestoreTransitionsRecursive(root, disabled);

            foreach (var descendant in root.GetVisualDescendants())
            {
                if (descendant is Avalonia.Controls.Control control)
                    DisableOrRestoreTransitionsRecursive(control, disabled);
            }
        }

        private static void DisableOrRestoreTransitionsRecursive(Avalonia.Controls.Control control, bool disabled)
        {
            if (control is not Animatable animatable)
                return;

            if (disabled)
            {
                if (animatable.Transitions is { } transitions)
                {
                    if (!OriginalTransitions.TryGetValue(animatable, out _))
                        OriginalTransitions.Add(animatable, transitions);
                    animatable.Transitions = null;
                }
            }
            else if (OriginalTransitions.TryGetValue(animatable, out var transitions))
            {
                animatable.Transitions = transitions;
                OriginalTransitions.Remove(animatable);
            }
        }

        private static void ApplyHelperServiceStartupRegistration(OptimizationLevel level)
        {
            if (!OperatingSystem.IsWindows())
                return;

            try
            {
                using var runKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if (runKey is null)
                    return;

                // For Low, Medium, High, Maximum -> enable pre-loading helper service at startup
                // For Light -> high-spec machine, do not register helper service
                if (level != OptimizationLevel.Light)
                {
                    var helperExe = GetHelperServiceExecutablePath();
                    if (!string.IsNullOrEmpty(helperExe))
                    {
                        runKey.SetValue(HelperServiceRegistryKey, $"\"{helperExe}\"");
                    }
                    else
                    {
                        var mainExe = GetExecutablePath();
                        if (!string.IsNullOrEmpty(mainExe))
                        {
                            runKey.SetValue(HelperServiceRegistryKey, $"\"{mainExe}\" --helper-service");
                        }
                    }
                }
                else
                {
                    runKey.DeleteValue(HelperServiceRegistryKey, false);
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[LauncherOptimizationService] Could not update registry for Helper Service: {ex.Message}");
            }
        }

        public static string? GetHelperServiceExecutablePath()
        {
            var baseDir = AppContext.BaseDirectory;
            var dedicatedExe = System.IO.Path.Combine(baseDir, "Piece Launcher Helper Service.exe");
            if (System.IO.File.Exists(dedicatedExe))
                return dedicatedExe;

            var procPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(procPath))
            {
                var dir = System.IO.Path.GetDirectoryName(procPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    var adjacentExe = System.IO.Path.Combine(dir, "Piece Launcher Helper Service.exe");
                    if (System.IO.File.Exists(adjacentExe))
                        return adjacentExe;
                }
            }

            return null;
        }

        public static string? GetExecutablePath()
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path) && !path.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                return path;

            var baseExe = System.IO.Path.Combine(AppContext.BaseDirectory, "Piece Launcher.exe");
            if (System.IO.File.Exists(baseExe))
                return baseExe;

            return path;
        }

        public static bool IsHelperServiceRunning()
        {
            try
            {
                if (System.Threading.Mutex.TryOpenExisting(@"Local\PieceLauncher.HelperService.SingleInstance", out var mutex))
                {
                    mutex.Dispose();
                    return true;
                }
            }
            catch
            {
            }

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    return Process.GetProcessesByName("Piece Launcher Helper Service").Length > 0;
                }
                catch
                {
                }
            }

            return false;
        }

        public static void StartHelperService()
        {
            if (IsHelperServiceRunning())
                return;

            try
            {
                var helperExe = GetHelperServiceExecutablePath();
                ProcessStartInfo startInfo;

                if (!string.IsNullOrEmpty(helperExe))
                {
                    startInfo = new ProcessStartInfo
                    {
                        FileName = helperExe,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                }
                else
                {
                    var mainExe = GetExecutablePath();
                    if (string.IsNullOrEmpty(mainExe) || !System.IO.File.Exists(mainExe))
                        return;

                    startInfo = new ProcessStartInfo
                    {
                        FileName = mainExe,
                        Arguments = "--helper-service",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                }

                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[LauncherOptimizationService] Could not start Helper Service: {ex.Message}");
            }
        }

        public static void StopHelperService()
        {
            if (!OperatingSystem.IsWindows())
                return;

            try
            {
                if (System.Threading.EventWaitHandle.TryOpenExisting(@"Local\PieceLauncher.HelperService.StopEvent", out var stopEvent))
                {
                    stopEvent.Set();
                    stopEvent.Dispose();
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[LauncherOptimizationService] Could not stop Helper Service: {ex.Message}");
            }

            // Also stop the dedicated helper executable if it is not consuming the event
            // (for example, after an interrupted startup).
            try
            {
                foreach (var process in Process.GetProcessesByName("Piece Launcher Helper Service"))
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(1500))
                    {
                        process.Kill();
                        process.WaitForExit();
                    }
                    process.Dispose();
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[LauncherOptimizationService] Could not terminate Helper Service process: {ex.Message}");
            }
        }

        public static void TriggerHelperServiceRefresh()
        {
            if (!OperatingSystem.IsWindows())
                return;

            try
            {
                if (System.Threading.EventWaitHandle.TryOpenExisting(@"Local\PieceLauncher.HelperService.RefreshEvent", out var refreshEvent))
                {
                    refreshEvent.Set();
                    refreshEvent.Dispose();
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[LauncherOptimizationService] Could not trigger Helper Service refresh: {ex.Message}");
            }
        }

        public static void EnsureHelperServiceRunning()
        {
            if (CurrentEffectiveLevel != OptimizationLevel.Light)
            {
                StartHelperService();
            }
            else
            {
                StopHelperService();
            }
        }
    }
}
