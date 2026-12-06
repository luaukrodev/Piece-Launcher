using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Threading;
using System;

namespace Piece_Launcher.Controls
{
    public sealed class SkeletonBlock : Border
    {
        private static readonly DispatcherTimer AnimationTimer = new()
        {
            Interval = TimeSpan.FromMilliseconds(650)
        };

        private static event EventHandler? AnimationTick;
        private static int _activeBlocks;
        private static bool _isHighlighted;

        private bool _isAttached;
        private bool _isAnimating;

        public SkeletonBlock()
        {
            Opacity = 0.28;
            Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(650)
                }
            };
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _isAttached = true;
            UpdateAnimationSubscription();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _isAttached = false;
            UpdateAnimationSubscription();
            base.OnDetachedFromVisualTree(e);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsVisibleProperty)
                UpdateAnimationSubscription();
        }

        private void UpdateAnimationSubscription()
        {
            var shouldAnimate = _isAttached && IsVisible;
            if (shouldAnimate == _isAnimating)
                return;

            _isAnimating = shouldAnimate;
            if (shouldAnimate)
            {
                AnimationTick += OnAnimationTick;
                if (++_activeBlocks == 1)
                {
                    AnimationTimer.Tick += OnAnimationTimerTick;
                    AnimationTimer.Start();
                }
            }
            else
            {
                AnimationTick -= OnAnimationTick;
                if (--_activeBlocks == 0)
                {
                    AnimationTimer.Stop();
                    AnimationTimer.Tick -= OnAnimationTimerTick;
                }
            }
        }

        private static void OnAnimationTimerTick(object? sender, EventArgs e)
        {
            _isHighlighted = !_isHighlighted;
            AnimationTick?.Invoke(null, EventArgs.Empty);
        }

        private void OnAnimationTick(object? sender, EventArgs e)
        {
            Opacity = _isHighlighted ? 0.62 : 0.28;
        }
    }
}
