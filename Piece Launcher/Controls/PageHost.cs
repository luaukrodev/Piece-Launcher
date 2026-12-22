using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Styling;
using Piece_Launcher.ViewModels.Pages;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Piece_Launcher.Controls
{
    public sealed class PageHost : Panel
    {
        public static readonly StyledProperty<object?> PageProperty =
            AvaloniaProperty.Register<PageHost, object?>(nameof(Page));

        private readonly Dictionary<object, Control> _views = new();
        private CancellationTokenSource? _fade;
        private object? _current;

        public object? Page
        {
            get => GetValue(PageProperty);
            set => SetValue(PageProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == PageProperty)
                Show(change.NewValue);
        }

        private void Show(object? page)
        {
            _fade?.Cancel();
            _fade = null;

            if (_current is ProfileManagementPageViewModel && _views.Remove(_current, out var discarded))
                Children.Remove(discarded);

            foreach (var child in Children)
                child.IsVisible = false;

            _current = page;
            if (page is null)
                return;

            if (!_views.TryGetValue(page, out var view))
            {
                view = this.FindDataTemplate(page)?.Build(page)
                    ?? throw new InvalidOperationException($"No view is registered for {page.GetType().Name}.");
                view.DataContext = page;
                _views.Add(page, view);
                Children.Add(view);
            }

            view.IsVisible = true;
            FadeIn(view);
        }

        private async void FadeIn(Control view)
        {
            if (Application.Current?.Resources.TryGetResource("PieceMotionBase", null, out var value) != true
                || value is not TimeSpan duration
                || duration <= TimeSpan.Zero)
                return;

            var animation = new Animation
            {
                Duration = duration,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } }
                }
            };

            _fade = new CancellationTokenSource();
            await animation.RunAsync(view, _fade.Token);
        }
    }
}
