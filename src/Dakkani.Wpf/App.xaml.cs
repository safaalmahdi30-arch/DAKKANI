using System.Windows;
using System.Windows.Threading;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Enums;
using Dakkani.Infrastructure;
using Dakkani.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf;

public partial class App : System.Windows.Application
{
    public static ServiceProvider Services { get; private set; } = null!;

    public static void ApplyTheme(ThemeMode mode)
    {
        var dictionaries = Current.Resources.MergedDictionaries;
        if (dictionaries.Count == 0) return;

        var targetUri = mode == ThemeMode.Dark
            ? new Uri("pack://application:,,,/Themes/DarkTheme.xaml", UriKind.Absolute)
            : new Uri("pack://application:,,,/Themes/LightTheme.xaml", UriKind.Absolute);

        if (dictionaries[0].Source != targetUri)
        {
            dictionaries[0] = new ResourceDictionary { Source = targetUri };
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var serviceCollection = new ServiceCollection();
        serviceCollection.AddDakkaniServices();
        Services = serviceCollection.BuildServiceProvider();

        var logger = Services.GetRequiredService<IErrorLogger>();

        DispatcherUnhandledException += (_, args) =>
        {
            logger.LogError("Unhandled UI exception", args.Exception, nameof(App));
            MessageBox.Show(
                $"حدث خطأ غير متوقع:\n{args.Exception.Message}\n\nتم تسجيل التفاصيل التقنية في سجل الأخطاء.",
                "DAKKANI | دكاني",
                MessageBoxButton.OK,
                MessageBoxImage.Error,
                MessageBoxResult.OK,
                MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                logger.LogError("Fatal domain exception", ex, nameof(App));
            }
        };

        var prefs = await Services.GetRequiredService<ILocalPreferencesService>().LoadAsync();
        ApplyTheme(prefs.ThemeMode);

        var splash = new SplashWindow();
        splash.Show();

        try
        {
            splash.SetStatus("جارٍ تهيئة قاعدة البيانات وفحص سلامتها...");
            var initializer = Services.GetRequiredService<IDatabaseInitializer>();
            await initializer.InitializeAsync();

            var authService = Services.GetRequiredService<IAuthService>();
            var needsSetup = await authService.IsFirstRunRequiredAsync();

            await Task.Delay(500);
            splash.Close();

            if (needsSetup)
            {
                var setupWindow = new FirstRunSetupWindow();
                if (setupWindow.ShowDialog() != true)
                {
                    Shutdown();
                    return;
                }
            }
            else
            {
                var loginWindow = new LoginWindow();
                if (loginWindow.ShowDialog() != true)
                {
                    Shutdown();
                    return;
                }
            }

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            logger.LogError("Startup failed", ex, nameof(App));
            splash.Close();
            MessageBox.Show(
                $"تعذر تشغيل نظام دكاني:\n{ex.Message}",
                "خطأ في التشغيل — DAKKANI | دكاني",
                MessageBoxButton.OK,
                MessageBoxImage.Error,
                MessageBoxResult.OK,
                MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services?.Dispose();
        base.OnExit(e);
    }
}
