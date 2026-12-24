using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using ITBS.Desktop.Localization;
using ITBS.Desktop.Services;
using ITBS.Desktop.ViewModels;
using ITBS.Desktop.ViewModels.Admin;
using ITBS.Desktop.ViewModels.Common;
using ITBS.Desktop.ViewModels.Student;
using ITBS.Desktop.ViewModels.Teacher;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => AppLog.Error((Exception)args.ExceptionObject, "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error(args.Exception, "Tâche non observée");
            args.SetObserved();
        };

        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ITBS", "appsettings.json"), optional: true)
            .AddEnvironmentVariables("ITBS_")
            .Build();

        Loc.Apply(configuration["Ui:Culture"] ?? "fr-FR");
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag)));

        var apiBase = configuration["Api:BaseUrl"] ?? "http://localhost:5180/";
        if (!apiBase.EndsWith('/')) apiBase += "/";

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<SessionState>();
        services.AddSingleton<Navigator>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<NotificationCenter>();
        services.AddHttpClient<ApiClient>(c =>
        {
            c.BaseAddress = new Uri(apiBase);
            c.Timeout = TimeSpan.FromSeconds(int.TryParse(configuration["Api:TimeoutSeconds"], out var t) ? t : 60);
        });
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<AuthViewModel>();
        services.AddSingleton<ShellViewModel>();

        // Pages (une instance par navigation)
        services.AddTransient<StudentDashboardViewModel>();
        services.AddTransient<ApplicationWizardViewModel>();
        services.AddTransient<ApplicationTrackingViewModel>();
        services.AddTransient<TeacherDashboardViewModel>();
        services.AddTransient<MyRequestsViewModel>();
        services.AddTransient<RequestEditorViewModel>();
        services.AddTransient<AdminDashboardViewModel>();
        services.AddTransient<ApplicationsViewModel>();
        services.AddTransient<ApplicationReviewViewModel>();
        services.AddTransient<TrainingRequestsAdminViewModel>();
        services.AddTransient<SessionsViewModel>();
        services.AddTransient<ClassroomsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<UsersViewModel>();
        services.AddTransient<CalendarViewModel>();
        services.AddTransient<NotificationsViewModel>();
        services.AddTransient<ProfileViewModel>();

        Services = services.BuildServiceProvider();
        _ = Services.GetRequiredService<NotificationCenter>(); // abonnement aux événements de session

        var window = new MainWindow
        {
            DataContext = Services.GetRequiredService<MainViewModel>(),
            FlowDirection = Loc.FlowDirection,
            Title = Loc.Get("AppName")
        };
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error(e.Exception, "Interface");
        e.Handled = true;
        MessageBox.Show(
            "Une erreur inattendue est survenue :\n" + e.Exception.Message +
            $"\n\nLe détail a été enregistré dans {AppLog.Directory}.",
            "ITBS – Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
