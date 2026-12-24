using CommunityToolkit.Mvvm.ComponentModel;
using ITBS.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop.ViewModels;

/// <summary>Racine de la fenêtre : écran d'authentification ou espace connecté.</summary>
public partial class MainViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    [ObservableProperty] private ObservableObject _current;

    public MainViewModel(IServiceProvider services, SessionState session)
    {
        _services = services;
        _current = services.GetRequiredService<AuthViewModel>();
        session.Started += async (_, _) =>
        {
            var shell = _services.GetRequiredService<ShellViewModel>();
            Current = shell;
            await shell.StartAsync();
        };
        session.Ended += (_, message) =>
        {
            _services.GetRequiredService<Navigator>().Reset();
            var auth = _services.GetRequiredService<AuthViewModel>();
            auth.ShowLogin(message);
            Current = auth;
        };
    }
}
