using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Piece_Launcher.Helpers;
using Piece_Launcher.Models;
using Piece_Launcher.Services;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Piece_Launcher.ViewModels.Pages
{
    public partial class ModDetailPageViewModel : ViewModelBase
    {
        private readonly IExploreService _exploreService;
        private readonly string _gameDirectory;
        private readonly Action _onBack;
        private readonly Action _onValidationFailed;
        private readonly Func<string?>? _getSelectedVersionName;
        private readonly Func<InstallTarget>? _getTarget;
        private readonly ILoadingService _loadingService = ServiceLocator.LoadingService;
        private readonly AutoDismissMessage _errorMessageAutoDismiss = new();

        [ObservableProperty] private ExploreProjectDetail? _project;
        [ObservableProperty] private bool _isLoading;
        [ObservableProperty] private bool _isInstallingContent;
        [ObservableProperty] private string? _errorMessage;
        [ObservableProperty] private string _supportedLoadersText = "";
        [ObservableProperty] private bool _isCompatible = true;
        [ObservableProperty] private string _installButtonText = "Install";
        [ObservableProperty] private string? _installButtonLoaderIcon;

        partial void OnErrorMessageChanged(string? value)
        {
            if (IsLoading || IsInstallingContent)
            {
                _errorMessageAutoDismiss.Cancel();
                return;
            }

            _errorMessageAutoDismiss.Schedule(value, () => ErrorMessage, () => ErrorMessage = null);
        }

        partial void OnIsLoadingChanged(bool value)
            => RefreshErrorMessageDismissal();

        partial void OnIsInstallingContentChanged(bool value)
            => RefreshErrorMessageDismissal();

        private void RefreshErrorMessageDismissal()
        {
            if (IsLoading || IsInstallingContent)
            {
                _errorMessageAutoDismiss.Cancel();
                return;
            }

            _errorMessageAutoDismiss.Schedule(ErrorMessage, () => ErrorMessage, () => ErrorMessage = null);
        }

        public bool HasSupportedLoaders => !string.IsNullOrWhiteSpace(SupportedLoadersText);

        partial void OnSupportedLoadersTextChanged(string value)
        {
            OnPropertyChanged(nameof(HasSupportedLoaders));
        }

        // Tab Management
        [ObservableProperty] private int _selectedTabIndex = 0;

        public bool IsDescriptionTab => SelectedTabIndex == 0;
        public bool IsGalleryTab => SelectedTabIndex == 1;
        public bool IsVersionsTab => SelectedTabIndex == 2;

        partial void OnSelectedTabIndexChanged(int value)
        {
            OnPropertyChanged(nameof(IsDescriptionTab));
            OnPropertyChanged(nameof(IsGalleryTab));
            OnPropertyChanged(nameof(IsVersionsTab));
        }

        public ObservableCollection<ExploreProjectVersion> Versions { get; } = new();
        public ObservableCollection<string> Gallery { get; } = new();
        public ObservableCollection<LoaderDisplayItem> SupportedLoaders { get; } = new();

        public ModDetailPageViewModel(
            IExploreService exploreService,
            string gameDirectory,
            Action onBack,
            Action onValidationFailed,
            Func<string?>? getSelectedVersionName = null,
            Func<InstallTarget>? getTarget = null)
        {
            _exploreService = exploreService;
            _gameDirectory = gameDirectory;
            _onBack = onBack;
            _onValidationFailed = onValidationFailed;
            _getSelectedVersionName = getSelectedVersionName;
            _getTarget = getTarget;
        }

        private InstallTarget GetTarget()
        {
            var target = _getTarget != null
                ? _getTarget.Invoke()
                : ExploreInstallHelper.ParseVersionName(_getSelectedVersionName?.Invoke());

            var loader = target.Loader?.ToLowerInvariant();
            if (string.Equals(loader, "vanilla", StringComparison.OrdinalIgnoreCase))
                loader = null;

            return new InstallTarget(target.GameVersion, loader);
        }

        public async Task LoadProjectAsync(string projectId)
        {
            using var loading = _loadingService.Begin();
            IsLoading = true;
            ErrorMessage = null;
            try
            {
                Project = await _exploreService.GetProjectDetailAsync(projectId);
                Project = Project with { Body = SanitizeMarkdownBody(Project.Body ?? "") };

                Gallery.Clear();
                foreach (var image in Project.Gallery)
                {
                    Gallery.Add(image);
                }

                await LoadVersionsAsync(projectId);
            }
            catch (Exception ex)
            {
                ErrorMessage = LocalizationHelper.Format("Lang_ModDetail_LoadProjectFailed", ex.Message);
            }
            finally
            {
                IsLoading = false;
            }
        }

        private async Task LoadVersionsAsync(string projectId)
        {
            using var loading = _loadingService.Begin();
            Versions.Clear();
            SupportedLoaders.Clear();
            SupportedLoadersText = "";
            try
            {
                var target = GetTarget();
                var versions = await _exploreService.GetProjectVersionsAsync(projectId, target.GameVersion);

                var distinctLoaders = versions
                    .SelectMany(version => version.Loaders)
                    .Where(loader => !string.IsNullOrWhiteSpace(loader))
                    .Select(FormatLoaderName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(loader => loader, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var loader in distinctLoaders)
                {
                    SupportedLoaders.Add(new LoaderDisplayItem(loader, GetLoaderIconPath(loader)));
                }

                SupportedLoadersText = string.Join(", ", distinctLoaders);

                foreach (var version in versions.Where(version =>
                    ExploreInstallHelper.IsCompatible(version, target, Project?.ProjectType)))
                {
                    Versions.Add(version);
                }

                IsCompatible = Versions.Count > 0;

                if (IsCompatible)
                {
                    UpdateInstallButton(target);
                }
                else
                {
                    InstallButtonText = LocalizationHelper.Get("Lang_ModDetail_UncompatibleVersion");
                    if (string.IsNullOrWhiteSpace(InstallButtonText))
                        InstallButtonText = "Uncompatible version";
                    InstallButtonLoaderIcon = null;
                    ErrorMessage = LocalizationHelper.Get("Lang_ModDetail_NoCompatibleVersion");
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = LocalizationHelper.Format("Lang_ModDetail_LoadVersionsFailed", ex.Message);
                IsCompatible = false;
                InstallButtonText = LocalizationHelper.Get("Lang_ModDetail_UncompatibleVersion");
                if (string.IsNullOrWhiteSpace(InstallButtonText))
                    InstallButtonText = "Uncompatible version";
                InstallButtonLoaderIcon = null;
            }
        }

        private void UpdateInstallButton(InstallTarget target)
        {
            var loader = !string.IsNullOrWhiteSpace(target.Loader) ? FormatLoaderName(target.Loader) : null;
            var gameVersion = target.GameVersion;

            if (!string.IsNullOrWhiteSpace(loader) && !string.IsNullOrWhiteSpace(gameVersion))
            {
                InstallButtonText = $"Download for {loader} {gameVersion}";
                InstallButtonLoaderIcon = GetLoaderIconPath(loader);
            }
            else if (!string.IsNullOrWhiteSpace(loader))
            {
                InstallButtonText = $"Download for {loader}";
                InstallButtonLoaderIcon = GetLoaderIconPath(loader);
            }
            else if (!string.IsNullOrWhiteSpace(gameVersion))
            {
                InstallButtonText = $"Download for {gameVersion}";
                InstallButtonLoaderIcon = null;
            }
            else
            {
                InstallButtonText = LocalizationHelper.Get("Lang_Versions_InstallBtn");
                InstallButtonLoaderIcon = null;
            }
        }

        public static string? GetLoaderIconPath(string loaderName) => loaderName.ToLowerInvariant() switch
        {
            "fabric" => "avares://Piece%20Launcher/Assets/Fabric.png",
            "forge" => "avares://Piece%20Launcher/Assets/Forge.png",
            "neoforge" => "avares://Piece%20Launcher/Assets/NeoForge.png",
            "quilt" => "avares://Piece%20Launcher/Assets/Quilt.png",
            _ => null
        };

        private static string FormatLoaderName(string loader) => loader.ToLowerInvariant() switch
        {
            "neoforge" => "NeoForge",
            "fabric" => "Fabric",
            "forge" => "Forge",
            "quilt" => "Quilt",
            _ => loader
        };

        [RelayCommand]
        private void GoBack()
        {
            _onBack?.Invoke();
        }

        [RelayCommand]
        private async Task InstallLatest()
        {
            if (!IsCompatible || Versions.Count == 0)
            {
                ErrorMessage = LocalizationHelper.Get("Lang_ModDetail_NoCompatibleVersion");
                _onValidationFailed?.Invoke();
                return;
            }

            var target = GetTarget();
            var best = ExploreInstallHelper.PickBest(Versions, target, Project?.ProjectType);

            if (best == null)
            {
                ErrorMessage = LocalizationHelper.Get("Lang_ModDetail_NoCompatibleVersion");
                _onValidationFailed?.Invoke();
                return;
            }

            await InstallVersion(best);
        }

        [RelayCommand]
        private async Task InstallVersion(ExploreProjectVersion version)
        {
            var target = GetTarget();
            if (!ExploreInstallHelper.IsCompatible(version, target, Project?.ProjectType))
            {
                ErrorMessage = LocalizationHelper.Get("Lang_ModDetail_NoCompatibleVersion");
                _onValidationFailed?.Invoke();
                return;
            }

            using var loading = _loadingService.Begin();
            IsInstallingContent = true;
            ErrorMessage = LocalizationHelper.Format("Lang_ModDetail_Installing", version.Name);
            try
            {
                string targetFolder = ExploreInstallHelper.GetTargetFolder(_gameDirectory, Project?.ProjectType);
                Directory.CreateDirectory(targetFolder);

                string destPath = Path.Combine(targetFolder, ExploreInstallHelper.SafeFileName(version.Filename));
                var temporaryPath = Path.Combine(targetFolder, $".{Guid.NewGuid():N}.download");
                try
                {
                    await _exploreService.DownloadFileAsync(version.DownloadUrl, temporaryPath);
                    File.Move(temporaryPath, destPath, true);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }

                var successMessage = LocalizationHelper.Format("Lang_ModDetail_Installed", version.Filename);
                ErrorMessage = successMessage;
            }
            catch (Exception ex)
            {
                ErrorMessage = LocalizationHelper.Format("Lang_ModDetail_InstallFailed", ex.Message);
            }
            finally
            {
                IsInstallingContent = false;
            }
        }

        [RelayCommand]
        private void SetSelectedTabIndex(string indexStr)
        {
            if (int.TryParse(indexStr, out var index))
                SelectedTabIndex = index;
        }

        private static string SanitizeMarkdownBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
                return body;

            // Remove HTML comments
            body = Regex.Replace(body, @"<!--.*?-->", "", RegexOptions.Singleline);

            // Replace <br>, <br/>, <br /> (including escaped variants like \<br\>) with newlines
            body = Regex.Replace(body, @"\\?<br\s*/?>\\?", "\n\n", RegexOptions.IgnoreCase);
            // Also handle markdown-escaped br: &lt;br&gt; and &lt;br /&gt;
            body = Regex.Replace(body, @"&lt;br\s*/?\s*&gt;", "\n\n", RegexOptions.IgnoreCase);

            // Convert <a href="url">text</a> to [text](url)
            body = Regex.Replace(body, @"<a\s+[^>]*href=[""']([^""']*)[""'][^>]*>(.*?)</a>", "[$2]($1)", RegexOptions.IgnoreCase | RegexOptions.Singleline);

            // Convert <img src="url" alt="text"> or <img src="url"> to ![text](url)
            body = Regex.Replace(body, @"<img\s+[^>]*src=[""']([^""']*)[""'][^>]*alt=[""']([^""']*)[""'][^>]*\/?>", "![$2]($1)", RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<img\s+[^>]*alt=[""']([^""']*)[""'][^>]*src=[""']([^""']*)[""'][^>]*\/?>", "![$1]($2)", RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<img\s+[^>]*src=[""']([^""']*)[""'][^>]*\/?>", "![]($1)", RegexOptions.IgnoreCase);

            // Convert <strong>text</strong> and <b>text</b> to **text**
            body = Regex.Replace(body, @"<(?:strong|b)\b[^>]*>(.*?)</(?:strong|b)>", "**$1**", RegexOptions.IgnoreCase | RegexOptions.Singleline);

            // Convert <em>text</em> and <i>text</i> to *text*
            body = Regex.Replace(body, @"<(?:em|i)\b[^>]*>(.*?)</(?:em|i)>", "*$1*", RegexOptions.IgnoreCase | RegexOptions.Singleline);

            // Convert <code> blocks or inline tags
            body = Regex.Replace(body, @"<code\b[^>]*>(.*?)</code>", "`$1`", RegexOptions.IgnoreCase | RegexOptions.Singleline);

            // Remove common block HTML tags (including hr, pre, blockquote)
            body = Regex.Replace(body, @"</?(?:p|div|center|details|summary|section|span|font|h[1-6]|ul|ol|li|table|tr|td|th|tbody|thead|blockquote|pre|hr|header|footer|nav|article|aside|main|figure|figcaption)\b[^>]*>", "", RegexOptions.IgnoreCase);

            // Strip ALL remaining HTML tags (catch-all safety net)
            body = Regex.Replace(body, @"<[^>]+>", "");

            // Remove any leftover literal `br` text that shows up after stripping (edge case)
            body = Regex.Replace(body, @"(?m)^\s*br\s*$", "");

            // Collapse 3+ consecutive newlines into 2
            body = Regex.Replace(body, @"\n{3,}", "\n\n");

            // Decode HTML entities
            body = System.Net.WebUtility.HtmlDecode(body);

            return body.Trim();
        }
    }
}
