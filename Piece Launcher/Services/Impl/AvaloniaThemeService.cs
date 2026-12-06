using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Piece_Launcher.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Piece_Launcher.Services.Impl
{
    public class AvaloniaThemeService : IThemeService
    {
        public IReadOnlyList<ThemeDefinition> AvailableThemes { get; } = new List<ThemeDefinition>
        {
            new ThemeDefinition("DarkOrange", "Dark Orange", true, new Dictionary<string, string>()),
            new ThemeDefinition("DarkPurple", "Dark Purple", true, new Dictionary<string, string>()),
            new ThemeDefinition("CrimsonRed", "Crimson Red", true, new Dictionary<string, string>()),
            new ThemeDefinition("ForestGreen", "Forest Green", true, new Dictionary<string, string>()),
            new ThemeDefinition("MidnightBlue", "Midnight Blue", true, new Dictionary<string, string>()),
            new ThemeDefinition("OceanTeal", "Ocean Teal", true, new Dictionary<string, string>()),
            new ThemeDefinition("Sakura", "Sakura", true, new Dictionary<string, string>()),
            new ThemeDefinition("DesertSand", "Desert Sand", false, new Dictionary<string, string>()),
            new ThemeDefinition("Monochrome", "Monochrome", true, new Dictionary<string, string>()),
            new ThemeDefinition("Light", "Light", false, new Dictionary<string, string>()),
            new ThemeDefinition("CyberPink", "Cyber Pink", true, new Dictionary<string, string>()),
            new ThemeDefinition("ArcticLight", "Arctic Light", false, new Dictionary<string, string>()),
            new ThemeDefinition("AmberGold", "Amber Gold", true, new Dictionary<string, string>()),
            new ThemeDefinition("MintDark", "Mint Dark", true, new Dictionary<string, string>()),
            new ThemeDefinition("GraphiteLight", "Graphite Light", false, new Dictionary<string, string>()),
            new ThemeDefinition("BlackWhite", "Black & White", true, new Dictionary<string, string>())
        };

        public ThemeDefinition CurrentTheme { get; private set; }

        public AvaloniaThemeService()
        {
            CurrentTheme = AvailableThemes[0];
        }

        public void ApplyTheme(string themeName)
        {
            var theme = AvailableThemes.FirstOrDefault(t =>
                string.Equals(t.Name, themeName, StringComparison.OrdinalIgnoreCase))
                ?? AvailableThemes[0];
            CurrentTheme = theme;

            var app = Application.Current;
            if (app == null) return;

            // Switch Avalonia theme variant (Light vs Dark) for FluentTheme controls
            app.RequestedThemeVariant = theme.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            
            var dictionaries = app.Resources.MergedDictionaries;
            if (dictionaries == null)
                return;

            try
            {
                var themeDictionaryIndex = -1;
                for (var i = 0; i < dictionaries.Count; i++)
                {
                    if (dictionaries[i] is ResourceInclude resourceInclude &&
                        resourceInclude.Source?.OriginalString.Contains("/Themes/", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        themeDictionaryIndex = i;
                        break;
                    }
                }

                var uri = new Uri($"avares://Piece%20Launcher/Themes/{theme.Name}Theme.axaml");
                var include = new ResourceInclude(new Uri("avares://Piece%20Launcher/")) { Source = uri };

                if (themeDictionaryIndex >= 0)
                    dictionaries[themeDictionaryIndex] = include;
                else
                    dictionaries.Add(include);
            }
            catch (Exception exception)
            {
                Trace.WriteLine($"Could not apply theme '{theme.Name}': {exception}");
            }
        }

        public void ApplyCustomAccentColor(Color color)
        {
            Application.Current!.Resources["AccentColor"] = color;
        }
    }
}
