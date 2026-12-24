using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using ITBS.Contracts;

namespace ITBS.Desktop.Services;

/// <summary>Session de l'utilisateur connecté (jeton JWT conservé en mémoire uniquement).</summary>
public partial class SessionState : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAuthenticated), nameof(IsStudent), nameof(IsTeacher), nameof(IsAdmin), nameof(IsSuperAdmin), nameof(RoleLabel))]
    private UserInfoDto? _user;

    public string? Token { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }

    public bool IsAuthenticated => Token is not null && User is not null;
    public bool IsStudent => User?.Role == UserRole.Student;
    public bool IsTeacher => User?.Role == UserRole.Teacher;
    public bool IsAdmin => User?.Role is UserRole.Admin or UserRole.SuperAdmin;
    public bool IsSuperAdmin => User?.Role == UserRole.SuperAdmin;
    public string RoleLabel => User?.Role.ToLabel() ?? "";

    /// <summary>Déclenché à la déconnexion ou à l'expiration (message éventuel à afficher sur l'écran de connexion).</summary>
    public event EventHandler<string?>? Ended;
    public event EventHandler? Started;

    public void Start(AuthResponse auth)
    {
        Token = auth.Token;
        ExpiresAtUtc = auth.ExpiresAtUtc;
        User = auth.User;
        Started?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateUser(UserInfoDto user) => User = user;

    /// <summary>Nouveau jeton (après changement de mot de passe : l'ancien est révoqué côté serveur).</summary>
    public void Renew(AuthResponse auth)
    {
        Token = auth.Token;
        ExpiresAtUtc = auth.ExpiresAtUtc;
        User = auth.User;
    }

    public void Logout() => End(null);

    public void Expire(string message) => End(message);

    private void End(string? message)
    {
        if (Token is null) return;
        Token = null;
        void Apply()
        {
            User = null;
            Ended?.Invoke(this, message);
        }
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Apply();
        else dispatcher.BeginInvoke(Apply);
    }
}
