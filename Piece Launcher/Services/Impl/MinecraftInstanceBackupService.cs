using Piece_Launcher.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Piece_Launcher.Services.Impl
{
    public sealed class MinecraftInstanceBackupService
    {
        private const int MaximumBackupsPerInstance = 10;

        public MinecraftInstanceBackupEntry[] List(MinecraftInstanceEntry instance)
        {
            var directory = GetBackupDirectory(instance);
            if (!Directory.Exists(directory))
                return Array.Empty<MinecraftInstanceBackupEntry>();

            return Directory.GetFiles(directory, "*.zip")
                .Select(path =>
                {
                    var info = new FileInfo(path);
                    return new MinecraftInstanceBackupEntry
                    {
                        FilePath = path,
                        Name = Path.GetFileNameWithoutExtension(path),
                        CreatedAt = info.CreationTimeUtc,
                        SizeBytes = info.Length
                    };
                })
                .OrderByDescending(backup => backup.CreatedAt)
                .ToArray();
        }

        public async Task<MinecraftInstanceBackupEntry> CreateAsync(
            MinecraftInstanceEntry instance,
            CancellationToken cancellationToken = default)
        {
            if (!Directory.Exists(instance.GameDirectory))
                throw new DirectoryNotFoundException("The instance directory no longer exists.");

            var directory = GetBackupDirectory(instance);
            Directory.CreateDirectory(directory);

            var fileName = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip";
            var finalPath = Path.Combine(directory, fileName);
            var temporaryPath = finalPath + ".tmp";

            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ZipFile.CreateFromDirectory(
                    instance.GameDirectory,
                    temporaryPath,
                    CompressionLevel.Optimal,
                    includeBaseDirectory: false);

                cancellationToken.ThrowIfCancellationRequested();
                if (File.Exists(finalPath))
                    File.Delete(finalPath);
                File.Move(temporaryPath, finalPath);

                Prune(directory, MaximumBackupsPerInstance);
            }, cancellationToken).ConfigureAwait(false);

            var info = new FileInfo(finalPath);
            return new MinecraftInstanceBackupEntry
            {
                FilePath = finalPath,
                Name = Path.GetFileNameWithoutExtension(finalPath),
                CreatedAt = info.CreationTimeUtc,
                SizeBytes = info.Length
            };
        }

        public async Task RestoreAsync(
            MinecraftInstanceEntry instance,
            MinecraftInstanceBackupEntry backup,
            CancellationToken cancellationToken = default)
        {
            if (!Directory.Exists(instance.GameDirectory))
                throw new DirectoryNotFoundException("The instance directory no longer exists.");
            if (!File.Exists(backup.FilePath))
                throw new FileNotFoundException("The selected backup no longer exists.", backup.FilePath);

            await Task.Run(() =>
            {
                var targetDirectory = Path.TrimEndingDirectorySeparator(
                    Path.GetFullPath(instance.GameDirectory));
                var parentDirectory = Path.GetDirectoryName(targetDirectory)
                    ?? throw new InvalidOperationException("The instance directory has no parent folder.");
                Directory.CreateDirectory(parentDirectory);

                var stagingDirectory = Path.Combine(parentDirectory, $".restore-{Guid.NewGuid():N}");
                var oldDirectory = Path.Combine(parentDirectory, $".old-{Guid.NewGuid():N}");

                try
                {
                    Directory.CreateDirectory(stagingDirectory);
                    cancellationToken.ThrowIfCancellationRequested();

                    using (var archive = ZipFile.OpenRead(backup.FilePath))
                    {
                        foreach (var entry in archive.Entries)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var destinationPath = Path.GetFullPath(
                                Path.Combine(stagingDirectory, entry.FullName));
                            var stagingPrefix = Path.TrimEndingDirectorySeparator(
                                stagingDirectory) + Path.DirectorySeparatorChar;

                            if (!destinationPath.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("The backup contains an invalid file path.");

                            if (entry.Length == 0 &&
                                entry.FullName.EndsWith("/", StringComparison.Ordinal))
                            {
                                Directory.CreateDirectory(destinationPath);
                                continue;
                            }

                            var destinationDirectory = Path.GetDirectoryName(destinationPath);
                            if (!string.IsNullOrEmpty(destinationDirectory))
                                Directory.CreateDirectory(destinationDirectory);

                            entry.ExtractToFile(destinationPath, overwrite: true);
                        }
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    Directory.Move(targetDirectory, oldDirectory);
                    try
                    {
                        Directory.Move(stagingDirectory, targetDirectory);
                    }
                    catch
                    {
                        if (Directory.Exists(oldDirectory) &&
                            !Directory.Exists(targetDirectory))
                        {
                            Directory.Move(oldDirectory, targetDirectory);
                        }
                        throw;
                    }

                    if (Directory.Exists(oldDirectory))
                        Directory.Delete(oldDirectory, recursive: true);
                }
                catch
                {
                    if (Directory.Exists(stagingDirectory))
                        Directory.Delete(stagingDirectory, recursive: true);
                    throw;
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        public void Delete(MinecraftInstanceEntry instance, MinecraftInstanceBackupEntry backup)
        {
            if (!string.Equals(
                Path.GetFullPath(Path.GetDirectoryName(backup.FilePath) ?? string.Empty),
                Path.GetFullPath(GetBackupDirectory(instance)),
                StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The backup does not belong to the selected instance.");
            }

            if (File.Exists(backup.FilePath))
                File.Delete(backup.FilePath);
        }

        private string GetBackupDirectory(MinecraftInstanceEntry instance)
            => Path.Combine(LauncherConfig.DataDirectory, "backups", instance.Id);

        private static void Prune(string directory, int keep)
        {
            var files = new DirectoryInfo(directory).GetFiles("*.zip")
                .OrderByDescending(file => file.CreationTimeUtc)
                .Skip(keep);

            foreach (var file in files)
                file.Delete();
        }
    }
}
