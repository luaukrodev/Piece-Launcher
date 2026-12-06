using Avalonia;
using System;
using System.Threading;
using Velopack;

namespace Piece_Launcher
{
    internal sealed class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            VelopackApp.Build().Run();

            if (args.Length > 0 && args[0].Equals("--helper-service", StringComparison.OrdinalIgnoreCase))
            {
                using var helperMutex = new Mutex(
                    initiallyOwned: true,
                    name: @"Local\PieceLauncher.HelperService.SingleInstance",
                    createdNew: out var isFirstHelper);
                if (!isFirstHelper)
                    return;

                Services.Impl.PieceLauncherHelperService.RunServiceLoop();
                return;
            }

            using var singleInstanceMutex = new Mutex(
                initiallyOwned: true,
                name: @"Local\PieceLauncher.SingleInstance",
                createdNew: out var isFirstInstance);
            if (!isFirstInstance)
                return;

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
#if DEBUG
                .WithDeveloperTools()
#endif
                .WithInterFont()
                .LogToTrace();
    }
}