using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Piece_Launcher.Controls
{
    public enum PieceIconKind
    {
        Minimize,
        Maximize,
        Close,
        Java,
        Profile,
        Versions,
        Mods,
        Community,
        Settings,
        Appearance,
        Home,
        Memory,
        Performance,
        Plus,
        Folder,
        Trash,
        Check,
        File,
        Directory,
        Jar,
        Play,
        Download,
        Search,
        ArrowDown,
        ArrowRight,
        ArrowUp,
        ChevronRight,
        ChevronLeft,
        Warning,
        Refresh,
        Rename,
        Json
    }

    public sealed class PieceIcon : Path
    {
        public static readonly StyledProperty<PieceIconKind> KindProperty =
            AvaloniaProperty.Register<PieceIcon, PieceIconKind>(nameof(Kind));

        public PieceIconKind Kind
        {
            get => GetValue(KindProperty);
            set => SetValue(KindProperty, value);
        }

        public PieceIcon()
        {
            Stretch = Stretch.Uniform;
            StrokeLineCap = PenLineCap.Round;
            Fill = Brushes.Transparent;
            StrokeThickness = 1.5;
            UpdateGeometry();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == KindProperty)
                UpdateGeometry();
        }

        private void UpdateGeometry()
        {
            Data = StreamGeometry.Parse(Kind switch
            {
                PieceIconKind.Minimize => "M5,17 L19,17",
                PieceIconKind.Maximize => "M4,4 L20,4 L20,20 L4,20 Z",
                PieceIconKind.Close => "M5,5 L19,19 M19,5 L5,19",
                PieceIconKind.Java => "M3,10 L12,3 L21,10 L21,20 L15,20 L15,13 L9,13 L9,20 L3,20 Z",
                PieceIconKind.Profile => "M12,4 A4,4 0 1 0 12,12 A4,4 0 1 0 12,4 M4,20 C4,16 8,15 12,15 C16,15 20,16 20,20",
                PieceIconKind.Versions => "M4,4 L12,4 L12,12 L4,12 Z M12,12 L20,12 L20,20 L12,20 Z M4,14 L10,14 M14,6 L20,6",
                PieceIconKind.Mods => "M13,2 L4,13 L11,13 L10,22 L20,10 L13,10 Z",
                PieceIconKind.Community => "M12,2 L21,8 L21,16 L12,22 L3,16 L3,8 Z",
                PieceIconKind.Settings => "M12,15 C10.34,15 9,13.66 9,12 C9,10.34 10.34,9 12,9 C13.66,9 15,10.34 15,12 C15,13.66 13.66,15 12,15 Z M19.43,12.97 C19.47,12.65 19.5,12.33 19.5,12 C19.5,11.67 19.47,11.34 19.43,11 L21.54,9.37 C21.73,9.22 21.78,8.95 21.66,8.73 L19.66,5.27 C19.54,5.05 19.27,4.97 19.05,5.05 L16.56,6.05 C16.04,5.65 15.48,5.32 14.87,5.07 L14.49,2.42 C14.46,2.18 14.25,2 14,2 L10,2 C9.75,2 9.54,2.18 9.51,2.42 L9.13,5.07 C8.52,5.32 7.96,5.66 7.44,6.05 L4.95,5.05 C4.73,4.96 4.46,5.05 4.34,5.27 L2.34,8.73 C2.21,8.95 2.27,9.22 2.46,9.37 L4.57,11 C4.53,11.34 4.5,11.67 4.5,12 C4.5,12.33 4.53,12.65 4.57,12.97 L2.46,14.63 C2.27,14.78 2.21,15.05 2.34,15.27 L4.34,18.73 C4.46,18.95 4.72,19.03 4.95,18.95 L7.44,17.95 C7.96,18.35 8.52,18.68 9.13,18.93 L9.51,21.58 C9.54,21.82 9.75,22 10,22 L14,22 C14.25,22 14.46,21.82 14.49,21.58 L14.87,18.93 C15.48,18.68 16.04,18.34 16.56,17.95 L19.05,18.95 C19.28,19.04 19.54,18.95 19.66,18.73 L21.66,15.27 C21.78,15.05 21.73,14.78 21.54,14.63 L19.43,12.97 Z",
                PieceIconKind.Appearance => "M12,2 A10,10 0 1 0 12,22 Z M12,2 L12,22 M12,2 A10,10 0 0 1 12,22",
                PieceIconKind.Home => "M3,11 L12,3 L21,11 M5,9 L5,21 L19,21 L19,9 M9,21 L9,14 L15,14 L15,21",
                PieceIconKind.Memory => "M4,6 L20,6 L20,18 L4,18 Z M8,6 L8,18 M12,6 L12,18 M16,6 L16,18 M2,10 L4,10 M2,14 L4,14 M20,10 L22,10 M20,14 L22,14",
                PieceIconKind.Performance => "M13,2 L4,13 L11,13 L10,22 L20,10 L13,10 Z",
                PieceIconKind.Plus => "M12,4 L12,20 M4,12 L20,12",
                PieceIconKind.Folder => "M3,6 L9,6 L11,8 L21,8 L21,18 L3,18 Z",
                PieceIconKind.Trash => "M6,7 L18,7 L17,21 L7,21 Z M4,5 L20,5 M9,5 L9,3 L15,3 L15,5 M10,10 L10,18 M14,10 L14,18",
                PieceIconKind.Check => "M4,12 L9,17 L20,6",
                PieceIconKind.File => "M6,2 L15,2 L18,5 L18,22 L6,22 Z M15,2 L15,6 L18,6",
                PieceIconKind.Directory => "M3,6 L9,6 L11,8 L21,8 L21,18 L3,18 Z",
                PieceIconKind.Jar => "M7,3 L17,3 L17,6 L19,8 L19,20 L5,20 L5,8 L7,6 Z M7,10 L17,10",
                PieceIconKind.Play => "M5,3 L20,12 L5,21 Z",
                PieceIconKind.Download => "M12,3 L12,15 M7,10 L12,15 L17,10 M4,20 L20,20",
                PieceIconKind.Search => "M10,3 A7,7 0 1 0 10,17 A7,7 0 1 0 10,3 M15,15 L21,21",
                PieceIconKind.ArrowDown => "M12,3 L12,19 M5,12 L12,19 L19,12",
                PieceIconKind.ArrowRight => "M4,12 L19,12 M12,5 L19,12 L12,19",
                PieceIconKind.ArrowUp => "M12,20 L12,5 M5,12 L12,5 L19,12",
                PieceIconKind.ChevronRight => "M9,5 L16,12 L9,19",
                PieceIconKind.ChevronLeft => "M15,5 L8,12 L15,19",
                PieceIconKind.Warning => "M12,3 L22,20 L2,20 Z M12,9.5 L12,14.5 M12,17.4 L12,17.5",
                PieceIconKind.Refresh => "M20,10 A8,8 0 1 1 17.66,4.34 M20,4 L20,10 L14,10",
                PieceIconKind.Rename => "M4,20 L5,15 L16,4 L20,8 L9,19 Z M14,6 L18,10",
                PieceIconKind.Json => "M10,4 C7,4 8,9 5,12 C8,15 7,20 10,20 M14,4 C17,4 16,9 19,12 C16,15 17,20 14,20",
                _ => "M12,12 Z"
            });
        }
    }
}
