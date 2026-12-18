using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using SigCompanion.Lib.Sigen;
using SigCompanion.ViewModels;
using SigCompanion.Views;
using System;
using System.Threading.Tasks;

namespace SigCompanion
{
    public partial class App : Application
    {
        public static MainViewModel? MainViewModel { get; private set; }
        public static Func<BatteryChargeAlert, Task>? PlayBatteryAlertAsync { get; set; }

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
#if DEBUG
            this.AttachDeveloperTools();
#endif
        }

        public override void OnFrameworkInitializationCompleted()
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    Telemetry.TrackUnhandledException(ex);
                }
            };
            Dispatcher.UIThread.UnhandledException += (_, e) => Telemetry.TrackUnhandledException(e.Exception);

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new MainWindow
                {
                    DataContext = new MainViewModel(PlayBatteryAlertAsync)
                };
            }
            else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
            {
                singleViewFactoryApplicationLifetime.MainViewFactory = () =>
                {
                    MainViewModel = new MainViewModel(PlayBatteryAlertAsync);
                    return new MainView { DataContext = MainViewModel };
                };
            }
            else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
            {
                MainViewModel = new MainViewModel(PlayBatteryAlertAsync);
                singleViewPlatform.MainView = new MainView
                {
                    DataContext = MainViewModel
                };
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}