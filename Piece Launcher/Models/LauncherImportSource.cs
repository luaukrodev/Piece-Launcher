namespace Piece_Launcher.Models
{
    public sealed record LauncherImportSource(
        string DisplayName,
        string LauncherName,
        string GameDirectory,
        string InstanceDirectory);

    public sealed class LauncherImportSelection : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        public LauncherImportSource Source { get; }
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        public LauncherImportSelection(LauncherImportSource source)
        {
            Source = source;
        }

        public string DisplayName => Source.DisplayName;
        public string LauncherName => Source.LauncherName;
        public string GameDirectory => Source.GameDirectory;
    }
}
