using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Piece_Launcher.Models;
using Piece_Launcher.Helpers;
using Piece_Launcher.ViewModels.Pages;
using System.Linq;

namespace Piece_Launcher.Views.Pages
{
    public partial class VersionsPageView : UserControl
    {
        public VersionsPageView()
        {
            InitializeComponent();
        }
        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private async void OnBrowseInstanceFolderClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (DataContext is not VersionsPageViewModel viewModel)
                return;

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null)
                return;
            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = LocalizationHelper.Get("Lang_Settings_BrowseLauncherFolder"),
                AllowMultiple = false
            });
            if (folders.Count == 0)
                return;
            var folder = folders[0].TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(folder))
                await viewModel.ImportLauncherDataAsync(folder);
        }

        private void OnInstanceImportSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (DataContext is VersionsPageViewModel viewModel && sender is ListBox listBox)
            {
                var sources = listBox.SelectedItems?.OfType<LauncherImportSource>()
                    ?? Enumerable.Empty<LauncherImportSource>();
                viewModel.SetSelectedImportSources(sources);
            }
        }
    }
}
