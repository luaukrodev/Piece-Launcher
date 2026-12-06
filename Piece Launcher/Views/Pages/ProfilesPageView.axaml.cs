using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using Avalonia.Threading;
using Piece_Launcher.ViewModels.Pages;
using System;
using System.ComponentModel;

namespace Piece_Launcher.Views.Pages
{
    public partial class ProfilesPageView : UserControl
    {
        private ProfilesPageViewModel? _viewModel;

        public ProfilesPageView()
        {
            InitializeComponent();
        }
        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);

            if (_viewModel != null)
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

            _viewModel = DataContext as ProfilesPageViewModel;

            if (_viewModel != null)
                _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ProfilesPageViewModel.ShowAddProfileForm) || _viewModel?.ShowAddProfileForm != true)
                return;

            // The form becomes visible in the next layout pass, so focus afterwards.
            Dispatcher.UIThread.Post(() =>
            {
                var nameBox = this.FindControl<TextBox>("ProfileNameBox");
                nameBox?.Focus();
                nameBox?.SelectAll();
            }, DispatcherPriority.Background);
        }

        private void OnProfileNameKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || _viewModel == null)
                return;

            if (_viewModel.AddOfflineProfileCommand.CanExecute(null))
                _viewModel.AddOfflineProfileCommand.Execute(null);

            e.Handled = true;
        }
    }
}
