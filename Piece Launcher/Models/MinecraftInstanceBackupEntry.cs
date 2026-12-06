using System;

namespace Piece_Launcher.Models
{
    public sealed class MinecraftInstanceBackupEntry
    {
        public string FilePath { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public DateTime CreatedAt { get; init; }
        public long SizeBytes { get; init; }

        public string DisplayName => CreatedAt.ToLocalTime().ToString("g");
        public string SizeText => SizeBytes < 1024 * 1024
            ? $"{Math.Max(1, SizeBytes / 1024)} KB"
            : $"{SizeBytes / (1024d * 1024d):0.0} MB";
    }
}
