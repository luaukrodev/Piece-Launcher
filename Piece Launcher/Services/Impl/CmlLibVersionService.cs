using CmlLib.Core;
using CmlLib.Core.Installers;
using CmlLib.Core.VersionMetadata;
using Piece_Launcher.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Piece_Launcher.Services.Impl
{
    public class CmlLibVersionService : IVersionService
    {
        private sealed record CachedVersionMetadata(string Name, string Type, DateTimeOffset ReleaseTime);

        private const string VersionCacheFileName = "minecraft_versions.json";
        private static readonly TimeSpan VersionCacheLifetime = TimeSpan.FromMinutes(10);
        private readonly MinecraftLauncher _launcher;

        public CmlLibVersionService(MinecraftLauncher launcher)
        {
            _launcher = launcher;
        }

        public async Task<IReadOnlyList<VersionEntry>> GetAllVersionsAsync(CancellationToken ct = default)
        {
            var hasCachedMetadata = PieceLauncherHelperService.TryGetCachedData<IReadOnlyList<CachedVersionMetadata>>(
                VersionCacheFileName,
                out var cachedMetadata);
            IReadOnlyList<CachedVersionMetadata> versionMetadata;
            if (PieceLauncherHelperService.TryGetCachedData<IReadOnlyList<CachedVersionMetadata>>(
                    VersionCacheFileName,
                    out var freshMetadata,
                    VersionCacheLifetime) &&
                freshMetadata is not null)
            {
                versionMetadata = freshMetadata;
            }
            else
            {
                try
                {
                    var metadata = await _launcher.GetAllVersionsAsync(ct);
                    versionMetadata = metadata
                        .Select(version => new CachedVersionMetadata(
                            version.Name,
                            version.Type ?? "release",
                            version.ReleaseTime))
                        .ToArray();
                    await PieceLauncherHelperService.CacheDataAsync(VersionCacheFileName, versionMetadata, ct);
                }
                catch (Exception ex) when (hasCachedMetadata && cachedMetadata is not null && !ct.IsCancellationRequested)
                {
                    System.Diagnostics.Trace.WriteLine(
                        $"[CmlLibVersionService] Using stale Minecraft version metadata: {ex.Message}");
                    versionMetadata = cachedMetadata;
                }
            }

            var installedNames = new HashSet<string>(await GetInstalledVersionNamesAsync(ct), StringComparer.OrdinalIgnoreCase);

            var list = new List<VersionEntry>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var v in versionMetadata)
            {
                bool isInstalled = installedNames.Contains(v.Name);
                list.Add(new VersionEntry(
                    v.Name,
                    v.Type ?? "release",
                    v.ReleaseTime,
                    isInstalled
                ));
                seenNames.Add(v.Name);
            }

            // Include local versions that might not be in Mojang's manifest (custom/modloader versions)
            foreach (var installed in installedNames)
            {
                if (!seenNames.Contains(installed))
                {
                    list.Insert(0, new VersionEntry(
                        installed,
                        "custom",
                        DateTimeOffset.UtcNow,
                        true
                    ));
                }
            }

            return list;
        }

        public Task<IReadOnlyList<string>> GetInstalledVersionNamesAsync(CancellationToken ct = default)
        {
            return Task.Run<IReadOnlyList<string>>(() =>
            {
                ct.ThrowIfCancellationRequested();

                var versionsDir = new DirectoryInfo(_launcher.MinecraftPath.Versions);
                if (!versionsDir.Exists)
                    return Array.Empty<string>();

                var installed = versionsDir.GetDirectories()
                    .Where(dir => IsVersionDownloaded(dir))
                    .Select(dir => dir.Name)
                    .Where(name => !name.StartsWith("BLClient", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                ct.ThrowIfCancellationRequested();
                return installed;
            }, ct);
        }

        public static bool IsVersionDownloaded(DirectoryInfo dir)
        {
            var jsonPath = Path.Combine(dir.FullName, $"{dir.Name}.json");
            if (!File.Exists(jsonPath))
                return false;

            // Direct jar file exists in the version directory
            var jarPath = Path.Combine(dir.FullName, $"{dir.Name}.jar");
            if (File.Exists(jarPath))
                return true;

            // Or it inherits from another version whose jar is downloaded
            try
            {
                using var jsonDoc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                if (jsonDoc.RootElement.TryGetProperty("inheritsFrom", out var inheritsElem))
                {
                    var parentVersion = inheritsElem.GetString();
                    if (!string.IsNullOrEmpty(parentVersion) && dir.Parent != null)
                    {
                        var parentJar = Path.Combine(dir.Parent.FullName, parentVersion, $"{parentVersion}.jar");
                        if (File.Exists(parentJar))
                            return true;
                    }
                }
            }
            catch
            {
                // ignored
            }

            return false;
        }

        public Task InstallVersionAsync(string versionName, IProgress<InstallProgress>? progress = null, CancellationToken ct = default)
            => InstallVersionAsync(_launcher, versionName, progress, ct);

        public static async Task InstallVersionAsync(
            MinecraftLauncher launcher,
            string versionName,
            IProgress<InstallProgress>? progress = null,
            CancellationToken ct = default)
        {
            progress?.Report(new InstallProgress("Initializing", 0, versionName));

            EventHandler<InstallerProgressChangedEventArgs> fileHandler = (s, e) =>
            {
                double pct = e.TotalTasks > 0 ? ((double)e.ProgressedTasks / e.TotalTasks) * 100.0 : 0;
                progress?.Report(new InstallProgress(e.EventType.ToString(), pct, e.Name));
            };

            EventHandler<ByteProgress> byteHandler = (s, e) =>
            {
                double pct = e.ToRatio() * 100.0;
                string sizeStr = e.TotalBytes > 0 
                    ? $"{e.ProgressedBytes / (1024 * 1024)}MB / {e.TotalBytes / (1024 * 1024)}MB"
                    : $"{e.ProgressedBytes / (1024 * 1024)}MB";
                progress?.Report(new InstallProgress("Downloading", pct, sizeStr));
            };

            try
            {
                launcher.FileProgressChanged += fileHandler;
                launcher.ByteProgressChanged += byteHandler;

                await launcher.InstallAsync(versionName, ct);
                progress?.Report(new InstallProgress("Completed", 100, versionName));
            }
            finally
            {
                launcher.FileProgressChanged -= fileHandler;
                launcher.ByteProgressChanged -= byteHandler;
            }
        }
    }
}
