using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Piece_Launcher.Helpers;
using Piece_Launcher.Models;
using Piece_Launcher.Services;
using System.Collections.ObjectModel;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Piece_Launcher.ViewModels.Pages
{
    public partial class ProfilesPageViewModel : ViewModelBase
    {
        private readonly LauncherConfig _config;
        private readonly IMicrosoftAuthService _microsoftAuthService;
        private readonly ILoadingService _loadingService;
        private readonly AutoDismissMessage _statusMessageAutoDismiss = new();
        
        public ObservableCollection<ProfileEntry> UserProfiles { get; }

        [ObservableProperty]
        private ProfileEntry? _selectedProfile;

        [ObservableProperty]
        private bool _showAddProfileForm;

        [ObservableProperty]
        private string _newProfileName = "Steve";

        [ObservableProperty]
        private string? _statusMessage;

        [ObservableProperty]
        private bool _isLoggingIn;

        [ObservableProperty]
        private bool _isLoadingProfiles;

        private int _pendingSkinLoads;

        public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

        public bool CanAddOfflineProfile => !string.IsNullOrWhiteSpace(NewProfileName);
        
        // This relies on the fact that the collection reference doesn't change, 
        // just its contents. We need to raise property changed when it's empty.
        public bool HasNoProfiles => UserProfiles.Count == 0;

        public event EventHandler<ProfileEntry?>? ProfileSelected;
        public event EventHandler<ProfileEntry>? ManageProfileRequested;
        public ProfilesPageViewModel(
            LauncherConfig config,
            ObservableCollection<ProfileEntry> sharedProfiles,
            ProfileEntry? currentSelected,
            IMicrosoftAuthService microsoftAuthService)
        {
            _config = config;
            _microsoftAuthService = microsoftAuthService;
            _loadingService = ServiceLocator.LoadingService;
            UserProfiles = sharedProfiles;
            _selectedProfile = currentSelected;
            _config.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(LauncherConfig.Language))
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        foreach (var profile in UserProfiles)
                            profile.RefreshDisplayType();
                    });
                }
            };

            UserProfiles.CollectionChanged += (s, e) =>
            {
                OnPropertyChanged(nameof(HasNoProfiles));
                SaveProfiles();
            };

            foreach (var profile in UserProfiles)
            {
                profile.HeadImage = SkinTextureService.CreateHeadImage(SkinTextureService.GetDefaultSkin());
                LoadHeadImage(profile);
            }
        }

        partial void OnStatusMessageChanged(string? value)
        {
            OnPropertyChanged(nameof(HasStatusMessage));
            if (string.IsNullOrWhiteSpace(value)
                || value == LocalizationHelper.Get("Lang_Profiles_Connecting"))
            {
                _statusMessageAutoDismiss.Cancel();
                return;
            }

            var duration = value == LocalizationHelper.Get("Lang_Profiles_SignedIn")
                ? TimeSpan.FromSeconds(3)
                : TimeSpan.FromSeconds(5);
            _statusMessageAutoDismiss.Schedule(
                value,
                () => StatusMessage,
                () => StatusMessage = null,
                duration);
        }

        partial void OnSelectedProfileChanged(ProfileEntry? value)
        {
            ProfileSelected?.Invoke(this, value);
        }

        [RelayCommand]
        private void ToggleAddForm()
        {
            ShowAddProfileForm = !ShowAddProfileForm;
            if (ShowAddProfileForm)
            {
                NewProfileName = "Steve";
            }
            else
            {
                StatusMessage = null;
            }
        }

        partial void OnNewProfileNameChanged(string value)
        {
            AddOfflineProfileCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand(CanExecute = nameof(CanAddOfflineProfile))]
        private void AddOfflineProfile()
        {
            var name = NewProfileName.Trim();
            if (string.IsNullOrEmpty(name)) return;

            if (UserProfiles.Any(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                StatusMessage = LocalizationHelper.Format("Lang_Profiles_NameExists", name);
                return;
            }

            var profile = new ProfileEntry { Name = name, Type = ProfileType.Offline };
            profile.HeadImage = SkinTextureService.CreateHeadImage(SkinTextureService.GetDefaultSkin());
            UserProfiles.Add(profile);
            LoadHeadImage(profile);
            SelectedProfile = profile;
            ShowAddProfileForm = false;
            StatusMessage = LocalizationHelper.Format("Lang_Profiles_OfflineCreated", name);
        }

        [RelayCommand]
        private async Task AddMicrosoftProfile()
        {
            using var loading = _loadingService.Begin();
            IsLoggingIn = true;
            StatusMessage = LocalizationHelper.Get("Lang_Profiles_Connecting");
            try
            {
                var session = await _microsoftAuthService.SignInAsync();
                if (string.IsNullOrWhiteSpace(session.UUID) || string.IsNullOrWhiteSpace(session.Username))
                    throw new InvalidOperationException(LocalizationHelper.Get("Lang_Profiles_IncompleteMicrosoftProfile"));

                var profile = UserProfiles.FirstOrDefault(candidate =>
                    candidate.Type == ProfileType.Microsoft &&
                    string.Equals(candidate.Id, session.UUID, StringComparison.OrdinalIgnoreCase));

                if (profile == null)
                {
                    profile = new ProfileEntry
                    {
                        Id = session.UUID,
                        Name = session.Username,
                        Type = ProfileType.Microsoft
                    };
                    profile.HeadImage = SkinTextureService.CreateHeadImage(SkinTextureService.GetDefaultSkin());
                    UserProfiles.Add(profile);
                    LoadHeadImage(profile);
                }

                SelectedProfile = profile;
                ShowAddProfileForm = false;
                StatusMessage = LocalizationHelper.Get("Lang_Profiles_SignedIn");
            }
            catch (Exception ex)
            {
                StatusMessage = LocalizationHelper.Format("Lang_Profiles_SignInFailed", ex.Message);
            }
            finally
            {
                IsLoggingIn = false;
            }
        }

        [RelayCommand]
        private void RemoveProfile(ProfileEntry profile)
        {
            DeleteProfile(profile);
        }

        public void DeleteProfile(ProfileEntry profile)
        {
            UserProfiles.Remove(profile);
            if (SelectedProfile == profile)
            {
                SelectedProfile = UserProfiles.FirstOrDefault();
            }
        }

        [RelayCommand]
        private void ManageProfile(ProfileEntry profile)
        {
            ManageProfileRequested?.Invoke(this, profile);
        }

        public void SaveProfile(ProfileEntry profile)
        {
            if (!UserProfiles.Contains(profile))
                return;

            SaveProfiles();
        }

        private void SaveProfiles()
        {
            _config.Profiles = UserProfiles.ToList();
            _config.Save();
        }

        private void LoadHeadImage(ProfileEntry profile)
        {
            _pendingSkinLoads++;
            IsLoadingProfiles = true;
            _ = LoadHeadImageAsync(profile);
        }

        private async Task LoadHeadImageAsync(ProfileEntry profile)
        {
            using var loading = _loadingService.Begin();
            try
            {
                var skin = await SkinTextureService.LoadProfileSkinAsync(profile);
                profile.HeadImage = SkinTextureService.CreateHeadImage(skin);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Could not load skin for profile '{profile.Name}': {ex.Message}");
                profile.HeadImage = SkinTextureService.CreateHeadImage(SkinTextureService.GetDefaultSkin());
            }
            finally
            {
                _pendingSkinLoads--;
                IsLoadingProfiles = _pendingSkinLoads > 0;
            }
        }
    }
}
