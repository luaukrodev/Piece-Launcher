using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;

namespace Piece_Launcher.Models
{
    public partial class ExploreProjectItem : ObservableObject
    {
        public ExploreProject Project { get; }

        [ObservableProperty] private bool _isCompatible = true;

        public ExploreProjectItem(ExploreProject project, bool isCompatible)
        {
            Project = project;
            _isCompatible = isCompatible;
        }

        public string Id => Project.Id;
        public string Title => Project.Title;
        public string Description => Project.Description;
        public string Author => Project.Author;
        public string? IconUrl => Project.IconUrl;
        public long Downloads => Project.Downloads;
        public string ProjectType => Project.ProjectType;
        public string Source => Project.Source;
        public IReadOnlyList<string> GameVersions => Project.GameVersions;
        public IReadOnlyList<string> Categories => Project.Categories;
        public DateTimeOffset DateModified => Project.DateModified;
    }
}
