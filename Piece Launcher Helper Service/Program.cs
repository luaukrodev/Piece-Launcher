using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Piece_Launcher_Helper_Service
{
    public class HelperServiceStatus
    {
        public DateTime LastRunUtc { get; set; } = DateTime.UtcNow;
        public bool Success { get; set; }
        public List<string> CachedItems { get; set; } = new();
        public string? Note { get; set; }
    }

    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, int min, int max);

        private static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(8)
        };

        private static string CacheDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PieceLauncher",
            "cache");

        private static string StatusFilePath =>
            Path.Combine(CacheDirectory, "helper_service_status.json");

        private static string LogFilePath =>
            Path.Combine(CacheDirectory, "helper_service.log");

        static Program()
        {
            HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
                "PieceLauncherHelperService/1.0 (contact: github.com/luaukrodev/Piece-Launcher)");
        }

        // GitHub repo for update checks
        private const string GitHubApiLatestRelease =
            "https://api.github.com/repos/luaukrodev/Piece-Launcher/releases/latest";

        private static string UpdateAvailableFilePath =>
            Path.Combine(CacheDirectory, "update_available.json");

        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                using var helperMutex = new Mutex(
                    initiallyOwned: true,
                    name: @"Local\PieceLauncher.HelperService.SingleInstance",
                    createdNew: out var isFirstHelper);

                if (!isFirstHelper)
                    return;

                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
                    }
                    catch
                    {
                        // Ignore priority adjustments
                    }
                }

                using var stopEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PieceLauncher.HelperService.StopEvent");
                using var refreshEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PieceLauncher.HelperService.RefreshEvent");

                stopEvent.Reset();
                refreshEvent.Reset();

                Log("[Piece Launcher Helper Service] Dedicated background resident service started.");

                // Initial warm-up: cache + update check
                _ = WarmCacheAsync().GetAwaiter().GetResult();
                CheckForUpdatesAsync().GetAwaiter().GetResult();
                TrimMemory();

                var waitHandles = new WaitHandle[] { stopEvent, refreshEvent };

                while (true)
                {
                    // Sleep for 60 minutes or wake on stop/refresh
                    var signaledIndex = WaitHandle.WaitAny(waitHandles, TimeSpan.FromMinutes(60));
                    if (signaledIndex == 0) // StopEvent signaled
                    {
                        Log("[Piece Launcher Helper Service] Stop signal received. Exiting.");
                        break;
                    }

                    // Refresh requested or 60 minutes elapsed
                    Log("[Piece Launcher Helper Service] Refreshing cache and checking for updates...");
                    _ = WarmCacheAsync().GetAwaiter().GetResult();
                    CheckForUpdatesAsync().GetAwaiter().GetResult();
                    TrimMemory();
                }
            }
            catch (Exception ex)
            {
                Log($"[Piece Launcher Helper Service] Fatal error in service loop: {ex}");
            }
        }

        /// <summary>
        /// Checks GitHub for a newer release of Piece Launcher.
        /// If a newer version is found and the main launcher is not running, opens it.
        /// </summary>
        private static async Task CheckForUpdatesAsync()
        {
            try
            {
                // Read the current installed version from the sibling exe's file version
                var currentVersion = GetCurrentLauncherVersion();
                Log($"[Piece Launcher Helper Service] Update check — current version: {currentVersion ?? "(unknown)"}");

                // Query GitHub latest release
                using var request = new HttpRequestMessage(HttpMethod.Get, GitHubApiLatestRelease);
                var response = await HttpClient.SendAsync(request).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    Log($"[Piece Launcher Helper Service] GitHub API returned {(int)response.StatusCode} — skipping update check.");
                    return;
                }

                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (!root.TryGetProperty("tag_name", out var tagProp))
                {
                    Log("[Piece Launcher Helper Service] GitHub response has no tag_name — skipping.");
                    return;
                }

                var latestTag = tagProp.GetString() ?? "";
                var latestVersion = latestTag.TrimStart('v', 'V').Trim();

                Log($"[Piece Launcher Helper Service] Latest GitHub release: {latestTag}");

                bool hasUpdate = IsNewerVersion(latestVersion, currentVersion);

                if (hasUpdate)
                {
                    Log($"[Piece Launcher Helper Service] Update available: {latestVersion} (installed: {currentVersion}).");

                    // Write an update-available marker so the main launcher can show a notification
                    Directory.CreateDirectory(CacheDirectory);
                    var updateInfo = new
                    {
                        LatestVersion = latestVersion,
                        TagName = latestTag,
                        CheckedAtUtc = DateTime.UtcNow
                    };
                    var infoJson = JsonSerializer.Serialize(updateInfo, new JsonSerializerOptions { WriteIndented = true });
                    await File.WriteAllTextAsync(UpdateAvailableFilePath, infoJson).ConfigureAwait(false);

                    // If the main launcher is not running, open it so the user can update
                    bool launcherRunning = IsMainLauncherRunning();
                    if (!launcherRunning)
                    {
                        Log("[Piece Launcher Helper Service] Main launcher is not running. Opening it to prompt update...");
                        OpenMainLauncher();
                    }
                    else
                    {
                        Log("[Piece Launcher Helper Service] Main launcher is already running — it will show the update notification on its own.");
                        // Signal the launcher that an update is available via a named event
                        try
                        {
                            if (OperatingSystem.IsWindows())
                            {
                                if (EventWaitHandle.TryOpenExisting(@"Local\PieceLauncher.UpdateAvailable", out var updateEvent))
                                {
                                    updateEvent.Set();
                                    updateEvent.Dispose();
                                }
                            }
                        }
                        catch { /* non-critical */ }
                    }
                }
                else
                {
                    Log($"[Piece Launcher Helper Service] No update available (latest: {latestVersion}, installed: {currentVersion}).");
                    // Remove any stale update marker
                    try { File.Delete(UpdateAvailableFilePath); } catch { }
                }
            }
            catch (Exception ex)
            {
                Log($"[Piece Launcher Helper Service] Update check failed: {ex.Message}");
            }
        }

        private static string? GetCurrentLauncherVersion()
        {
            try
            {
                var launcherExe = Path.Combine(AppContext.BaseDirectory, "Piece Launcher.exe");
                if (!File.Exists(launcherExe))
                    return null;

                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(launcherExe);
                return info.ProductVersion?.Trim() ?? info.FileVersion?.Trim();
            }
            catch
            {
                return null;
            }
        }

        private static bool IsMainLauncherRunning()
        {
            try
            {
                // Check via mutex — the main launcher holds this if it's running
                if (OperatingSystem.IsWindows())
                {
                    if (EventWaitHandle.TryOpenExisting(@"Local\PieceLauncher.SingleInstance", out var existing))
                    {
                        existing.Dispose();
                        return true;
                    }
                }

                // Fallback: look for the process by name
                var processes = Process.GetProcessesByName("Piece Launcher");
                return processes.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static void OpenMainLauncher()
        {
            try
            {
                var launcherExe = Path.Combine(AppContext.BaseDirectory, "Piece Launcher.exe");
                if (!File.Exists(launcherExe))
                {
                    Log($"[Piece Launcher Helper Service] Cannot open launcher — exe not found at: {launcherExe}");
                    return;
                }

                var psi = new ProcessStartInfo(launcherExe)
                {
                    UseShellExecute = true,
                    WorkingDirectory = AppContext.BaseDirectory
                };
                Process.Start(psi);
                Log($"[Piece Launcher Helper Service] Launched: {launcherExe}");
            }
            catch (Exception ex)
            {
                Log($"[Piece Launcher Helper Service] Failed to open launcher: {ex.Message}");
            }
        }

        /// <summary>
        /// Returns true if <paramref name="remote"/> is strictly newer than <paramref name="local"/>.
        /// Falls back to string comparison if versions cannot be parsed.
        /// </summary>
        private static bool IsNewerVersion(string remote, string? local)
        {
            if (string.IsNullOrWhiteSpace(local))
                return !string.IsNullOrWhiteSpace(remote); // assume update if we don't know local

            if (Version.TryParse(remote, out var rv) && Version.TryParse(local, out var lv))
                return rv > lv;

            // Fallback: string comparison (handles "0.9.0-alpha" style)
            return string.Compare(remote, local, StringComparison.OrdinalIgnoreCase) > 0;
        }

        private static void TrimMemory()
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect();
                if (OperatingSystem.IsWindows())
                {
                    SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
                }
            }
            catch
            {
            }
        }

        private static async Task<HelperServiceStatus> WarmCacheAsync(CancellationToken cancellationToken = default)
        {
            var status = new HelperServiceStatus();
            Directory.CreateDirectory(CacheDirectory);

            var targets = new (string Name, string Url, string LocalFilename)[]
            {
                (
                    "Mojang Version Manifest",
                    "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json",
                    "version_manifest_v2.json"
                ),
                (
                    "Fabric Game Versions",
                    "https://meta.fabricmc.net/v2/versions/game",
                    "fabric_game_versions.json"
                ),
                (
                    "Quilt Game Versions",
                    "https://meta.quiltmc.org/v3/versions/game",
                    "quilt_game_versions.json"
                ),
                (
                    "NeoForge Metadata",
                    "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml",
                    "neoforge_metadata.xml"
                ),
                (
                    "Modrinth Featured Mods",
                    "https://api.modrinth.com/v2/search?limit=20&facets=[[%22project_type:mod%22]]",
                    "modrinth_featured_mods.json"
                )
            };

            var downloadTasks = new List<Task>();
            var lockObj = new object();

            foreach (var target in targets)
            {
                downloadTasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        var response = await HttpClient.GetAsync(target.Url, cancellationToken).ConfigureAwait(false);
                        if (response.IsSuccessStatusCode)
                        {
                            var content = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                            var localPath = Path.Combine(CacheDirectory, target.LocalFilename);
                            await File.WriteAllBytesAsync(localPath, content, cancellationToken).ConfigureAwait(false);

                            lock (lockObj)
                            {
                                status.CachedItems.Add(target.Name);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"[Piece Launcher Helper Service] Could not fetch {target.Name}: {ex.Message}");
                    }
                }, cancellationToken));
            }

            await Task.WhenAll(downloadTasks).ConfigureAwait(false);

            status.Success = status.CachedItems.Count > 0;
            status.LastRunUtc = DateTime.UtcNow;

            try
            {
                var json = JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(StatusFilePath, json, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log($"[Piece Launcher Helper Service] Could not write status file: {ex.Message}");
            }

            return status;
        }

        private static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(CacheDirectory);
                File.AppendAllText(LogFilePath, $"[{DateTime.UtcNow:O}] {message}{Environment.NewLine}");
            }
            catch { }
            Trace.WriteLine(message);
        }
    }
}
