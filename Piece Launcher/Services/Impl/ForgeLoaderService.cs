using CmlLib.Core;
using CmlLib.Core.Installer.Forge;
using Piece_Launcher.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Piece_Launcher.Services.Impl
{
    public class ForgeLoaderService : IModLoaderService
    {
        private readonly MinecraftLauncher _launcher;

        public ForgeLoaderService(MinecraftLauncher launcher)
        {
            _launcher = launcher;
        }

        public string LoaderName => "Forge";

        public async Task<IReadOnlyList<LoaderVersionEntry>> GetAvailableVersionsAsync(string minecraftVersion, CancellationToken ct = default)
        {
            var versions = await PieceLauncherHelperService.GetCachedLoaderVersionsAsync(
                LoaderName,
                minecraftVersion,
                () => FetchAvailableVersionsAsync(minecraftVersion, ct),
                ct);
            return versions.Select(version => version with
            {
                IsInstalled = IsForgeInstalled(minecraftVersion, version.Version)
            }).ToArray();
        }

        private async Task<IReadOnlyList<LoaderVersionEntry>> FetchAvailableVersionsAsync(string minecraftVersion, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var installer = new ForgeInstaller(_launcher);
            var versions = await installer.GetForgeVersions(minecraftVersion);
            ct.ThrowIfCancellationRequested();
            return versions.Select(v => new LoaderVersionEntry(
                v.ForgeVersionName ?? "",
                minecraftVersion,
                v.IsRecommendedVersion,
                IsForgeInstalled(minecraftVersion, v.ForgeVersionName ?? "")
            )).ToList();
        }

        public async Task<string> InstallAsync(string minecraftVersion, string loaderVersion, IProgress<InstallProgress>? progress = null, CancellationToken ct = default)
        {
            progress?.Report(new InstallProgress("Preparing Forge", 10, $"{minecraftVersion} - {loaderVersion}"));
            var installer = new ForgeInstaller(_launcher);
            
            // If loaderVersion is empty, pick recommended or latest
            if (string.IsNullOrEmpty(loaderVersion))
            {
                var available = await installer.GetForgeVersions(minecraftVersion);
                var recommended = available.FirstOrDefault(v => v.IsRecommendedVersion) ?? available.FirstOrDefault();
                if (recommended == null)
                    throw new InvalidOperationException($"No Forge versions found for Minecraft {minecraftVersion}");
                loaderVersion = recommended.ForgeVersionName ?? "";
            }

            progress?.Report(new InstallProgress("Installing Forge", 50, $"{loaderVersion}"));
            var result = await installer.Install(minecraftVersion, loaderVersion);
            progress?.Report(new InstallProgress("Forge Installed", 100, result));
            return result;
        }

        public Task<bool> IsInstalledAsync(string minecraftVersion, CancellationToken ct = default)
        {
            var versionsDir = new DirectoryInfo(_launcher.MinecraftPath.Versions);
            if (!versionsDir.Exists) return Task.FromResult(false);

            bool exists = versionsDir.GetDirectories().Any(d =>
                d.Name.Contains(minecraftVersion, StringComparison.OrdinalIgnoreCase) &&
                d.Name.Contains("forge", StringComparison.OrdinalIgnoreCase) &&
                CmlLibVersionService.IsVersionDownloaded(d));

            return Task.FromResult(exists);
        }

        private bool IsForgeInstalled(string minecraftVersion, string forgeVersion)
        {
            var versionsDir = new DirectoryInfo(_launcher.MinecraftPath.Versions);
            if (!versionsDir.Exists) return false;

            return versionsDir.GetDirectories().Any(d =>
                d.Name.Contains(minecraftVersion, StringComparison.OrdinalIgnoreCase) &&
                d.Name.Contains(forgeVersion, StringComparison.OrdinalIgnoreCase) &&
                CmlLibVersionService.IsVersionDownloaded(d));
        }
    }
}
