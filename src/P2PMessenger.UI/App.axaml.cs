using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;
using P2PMessenger.Application;
using P2PMessenger.Application.Background;
using P2PMessenger.Application.Connections;
using P2PMessenger.Application.Errors;
using P2PMessenger.Application.Internet;
using P2PMessenger.UI.Services;
using P2PMessenger.UI.ViewModels;
using P2PMessenger.UI.Views;

namespace P2PMessenger.UI;

public partial class App : Avalonia.Application
{
    private readonly AppPlatform platform;
    private readonly ILoggerFactory loggers;
    private readonly GlobalFailureHandler failures;
    private MainView? activityView;

    public App()
        : this(AppPlatform.WithoutKeyStore)
    {
    }

    public App(AppPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        this.platform = platform;
        loggers = AppLoggers.Create(platform, BuildInfo.IsDebug);
        failures = new GlobalFailureHandler(loggers.CreateLogger<GlobalFailureHandler>());
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        switch (ApplicationLifetime)
        {
            case IActivityApplicationLifetime activityLifetime:
                AppServices activityServices = CreateServices(() => activityView is null ? null : TopLevel.GetTopLevel(activityView));
                MainViewModel activityShell = new(activityServices);
                InstallErrorHandler(activityShell);
                StartOnce startOnce = new(activityShell.StartAsync);
                BackgroundCoordinator? background = activityServices.Background is null ? null : new(activityServices, startOnce.RunAsync);

                activityLifetime.MainViewFactory = () =>
                {
                    _ = startOnce.RunAsync(CancellationToken.None);
                    background?.EnsureRunning();
                    return activityView = new MainView { DataContext = activityShell };
                };
                if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
                {
                    activatable.Deactivated += (_, e) => OnActivation(activityShell, e, false);
                    activatable.Activated += (_, e) =>
                    {
                        OnActivation(activityShell, e, true);
                        if (e.Kind == ActivationKind.Background)
                        {
                            background?.EnsureRunning();
                        }
                    };
                }

                if (background is null)
                {
                    _ = startOnce.RunAsync(CancellationToken.None);
                }

                break;

            case IClassicDesktopStyleApplicationLifetime desktopLifetime:
                AppServices desktopServices = CreateServices(() => desktopLifetime.MainWindow);
                MainViewModel desktopShell = new(desktopServices);
                InstallErrorHandler(desktopShell);
                MainWindow window = new() { DataContext = desktopShell };
                window.Deactivated += (_, _) => desktopShell.EnterBackground();
                window.Activated += (_, _) => desktopShell.EnterForeground();
                desktopLifetime.MainWindow = window;
                desktopLifetime.Exit += (_, _) =>
                {
                    desktopServices.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    loggers.Dispose();
                };
                _ = desktopShell.StartAsync(CancellationToken.None);
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void OnActivation(MainViewModel shell, ActivatedEventArgs activation, bool foreground)
    {
        if (activation.Kind != ActivationKind.Background)
        {
            return;
        }

        if (foreground)
        {
            shell.EnterForeground();
        }
        else
        {
            shell.EnterBackground();
        }
    }

    private void InstallErrorHandler(MainViewModel shell) =>
        new GlobalErrorHandler(failures, new AvaloniaUiThread(), shell.ShowUnexpectedError).Install();

    private AppServices CreateServices(Func<TopLevel?> topLevel)
    {
        TopLevelServices topLevelServices = new(topLevel);
        ISettingsStore settings = platform.Settings ?? new InMemorySettingsStore();
        AppServices services = new(
            platform.CreateLocalData(),
            MessengerSetup.InMemory() with { Loggers = loggers, Failures = failures, Discovery = DiscoverySetup.LocalNetwork(platform.LocalInterfaces), Tor = platform.Tor },
            new AvaloniaUiThread(),
            topLevelServices,
            topLevelServices,
            platform.QrScanner ?? NoQrScanner.Instance)
        {
            Background = platform.Background,
            TorSettings = new InternetRouteSettings(settings),
            Appearance = new AppearanceSettings(settings),
            CanSendPcCopy = platform.CanSendPcCopy,
            CanReceivePcCopy = platform.CanReceivePcCopy,
        };
        RequestedThemeVariant = ToThemeVariant(services.Appearance.Theme);
        services.Appearance.Changed += (_, _) => services.UiThread.Post(() => RequestedThemeVariant = ToThemeVariant(services.Appearance.Theme));
        if (platform.PassphraseSetChanged is { } passphraseSetChanged)
        {
            services.PassphraseSetChanged += (_, set) => passphraseSetChanged(set);
        }

        return services;
    }

    private static ThemeVariant ToThemeVariant(AppTheme theme) => theme switch
    {
        AppTheme.Light => ThemeVariant.Light,
        AppTheme.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
