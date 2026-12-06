using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Piece_Launcher.Models;

namespace Piece_Launcher.Services.Impl
{
    public class HelperServiceStatus
    {
        public DateTime LastRunUtc { get; set; } = DateTime.UtcNow;
        public bool Success { get; set; }
        public List<string> CachedItems { get; set; } = new();
        public string? Note { get; set; }
    }

    public static class PieceLauncherHelperService
    {
        private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);

        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, int min, int max);

        private static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(8)
        };

        private static string StatusFilePath =>
            Path.Combine(LauncherConfig.CacheDirectory, "helper_service_status.json");

        public static bool TryGetCachedData<T>(string fileName, out T? data, TimeSpan? maxAge = null)
        {
            data = default;
            try
            {
                var path = GetCacheFilePath(fileName);
                if (!File.Exists(path) ||
                    (maxAge.HasValue && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > maxAge.Value))
                {
                    return false;
                }

                data = JsonSerializer.Deserialize<T>(File.ReadAllText(path));
                return data is not null;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[Piece Launcher Helper Service] Could not read cache '{fileName}': {ex.Message}");
                return false;
            }
        }

        public static async Task CacheDataAsync<T>(string fileName, T data, CancellationToken cancellationToken = default)
        {
            try
            {
                var path = GetCacheFilePath(fileName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var json = JsonSerializer.Serialize(data);
                await File.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[Piece Launcher Helper Service] Could not write cache '{fileName}': {ex.Message}");
            }
        }

        public static async Task<IReadOnlyList<LoaderVersionEntry>> GetCachedLoaderVersionsAsync(
            string loaderName,
            string minecraftVersion,
            Func<Task<IReadOnlyList<LoaderVersionEntry>>> fetchVersions,
            CancellationToken cancellationToken = default)
        {
            var fileName = $"loader_versions_{NormalizeCachePart(loaderName)}_{NormalizeCachePart(minecraftVersion)}.json";
            if (TryGetCachedData<IReadOnlyList<LoaderVersionEntry>>(fileName, out var cached, CacheLifetime))
                return cached!;

            var hasStaleCache = TryGetCachedData<IReadOnlyList<LoaderVersionEntry>>(fileName, out var stale);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var versions = await fetchVersions().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                if (versions.Count > 0)
                    await CacheDataAsync(fileName, versions, cancellationToken).ConfigureAwait(false);
                else if (hasStaleCache && stale is not null)
                    return stale;

                return versions;
            }
            catch (Exception ex) when (hasStaleCache && stale is not null && !cancellationToken.IsCancellationRequested)
            {
                Trace.WriteLine($"[Piece Launcher Helper Service] Using stale {loaderName} versions for Minecraft {minecraftVersion}: {ex.Message}");
                return stale;
            }
        }

        public static void InvalidateVersionCaches()
        {
            var cacheDirectory = LauncherConfig.CacheDirectory;
            if (!Directory.Exists(cacheDirectory))
                return;

            var cacheFiles = Directory.EnumerateFiles(cacheDirectory)
                .Where(path =>
                {
                    var name = Path.GetFileName(path);
                    return name.Equals("minecraft_versions.json", StringComparison.OrdinalIgnoreCase) ||
                           name.StartsWith("loader_versions_", StringComparison.OrdinalIgnoreCase) ||
                           name.Equals("version_manifest_v2.json", StringComparison.OrdinalIgnoreCase) ||
                           name.Equals("fabric_game_versions.json", StringComparison.OrdinalIgnoreCase) ||
                           name.Equals("quilt_game_versions.json", StringComparison.OrdinalIgnoreCase) ||
                           name.Equals("neoforge_metadata.xml", StringComparison.OrdinalIgnoreCase);
                })
                .ToArray();

            foreach (var path in cacheFiles)
                File.Delete(path);
        }

        private static string GetCacheFilePath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) ||
                !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal))
            {
                throw new ArgumentException("The cache file name is invalid.", nameof(fileName));
            }

            return Path.Combine(LauncherConfig.CacheDirectory, fileName);
        }

        private static string NormalizeCachePart(string value)
        {
            var normalized = new string(value
                .Where(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_')
                .ToArray());
            if (string.IsNullOrWhiteSpace(normalized))
                throw new ArgumentException("The cache key is invalid.", nameof(value));

            return normalized.ToLowerInvariant();
        }

        static PieceLauncherHelperService()
        {
            HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("PieceLauncherHelperService/1.0 (contact: github.com/luaukrodev/Piece-Launcher)");
        }

        private static void Log(string message)
        {
            try
            {
                var dir = LauncherConfig.CacheDirectory;
                Directory.CreateDirectory(dir);
                var logFile = Path.Combine(dir, "helper_service.log");
                File.AppendAllText(logFile, $"[{DateTime.UtcNow:O}] {message}{Environment.NewLine}");
            }
            catch { }
            Trace.WriteLine(message);
        }

        public static void RunServiceLoop()
        {
            try
            {
                Log("[Piece Launcher Helper Service] Background resident service initializing...");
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

                Log("[Piece Launcher Helper Service] Background resident service started. Warming cache...");

                // Initial warm up on start
                _ = WarmCacheAsync().GetAwaiter().GetResult();
                Log("[Piece Launcher Helper Service] Cache warmed. Trimming memory...");
                TrimMemory();
                Log("[Piece Launcher Helper Service] Memory trimmed. Entering sleep loop...");

                var waitHandles = new WaitHandle[] { stopEvent, refreshEvent };

                while (true)
                {
                    // Sleep for 60 minutes, or wake if stopped or explicitly requested to refresh
                    var signaledIndex = WaitHandle.WaitAny(waitHandles, TimeSpan.FromMinutes(60));
                    Log($"[Piece Launcher Helper Service] WaitAny signaled with index: {signaledIndex}");
                    if (signaledIndex == 0) // stopEvent was signaled
                    {
                        Log("[Piece Launcher Helper Service] Stop signal received. Exiting.");
                        break;
                    }

                    // Either refreshEvent was signaled or 60 minutes elapsed:
                    _ = WarmCacheAsync().GetAwaiter().GetResult();
                    TrimMemory();
                }
            }
            catch (Exception ex)
            {
                Log($"[Piece Launcher Helper Service] Fatal error in service loop: {ex}");
            }
        }

        public static void TrimMemory()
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

        public static async Task<HelperServiceStatus> WarmCacheAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            var status = new HelperServiceStatus();
            var cacheDir = LauncherConfig.CacheDirectory;
            Directory.CreateDirectory(cacheDir);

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
                        progress?.Report($"Fetching {target.Name}...");
                        var response = await HttpClient.GetAsync(target.Url, cancellationToken).ConfigureAwait(false);
                        if (response.IsSuccessStatusCode)
                        {
                            var content = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                            var localPath = Path.Combine(cacheDir, target.LocalFilename);
                            await File.WriteAllBytesAsync(localPath, content, cancellationToken).ConfigureAwait(false);

                            lock (lockObj)
                            {
                                status.CachedItems.Add(target.Name);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"[Piece Launcher Helper Service] Could not fetch {target.Name}: {ex.Message}");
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
                Trace.WriteLine($"[Piece Launcher Helper Service] Could not write status file: {ex.Message}");
            }

            return status;
        }

        public static HelperServiceStatus? GetLastRunStatus()
        {
            try
            {
                if (File.Exists(StatusFilePath))
                {
                    var json = File.ReadAllText(StatusFilePath);
                    return JsonSerializer.Deserialize<HelperServiceStatus>(json);
                }
            }
            catch
            {
                // Ignore parse errors
            }
            return null;
        }
    }
}
