using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;

namespace ITBS.Desktop.ViewModels.Common;

public partial class ProfileViewModel : PageViewModel
{
    public ProfileViewModel() => Title = "Mon profil";

    [ObservableProperty] private UserInfoDto? _user;
    [ObservableProperty] private string _firstName = "";
    [ObservableProperty] private string _lastName = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _currentPassword = "";
    [ObservableProperty] private string _newPassword = "";
    [ObservableProperty] private string _confirmPassword = "";
    [ObservableProperty] private string? _passwordError;

    /// <summary>L'identité d'un étudiant (nom, prénom) est modifiée via son dossier, contrôlé par la scolarité.</summary>
    public bool CanEditName => !Session.IsStudent;

    protected override async Task OnLoadAsync()
    {
        User = await Api.GetAsync<UserInfoDto>("api/auth/me");
        FirstName = User.FirstName;
        LastName = User.LastName;
        Phone = User.Phone ?? "";
    }

    [RelayCommand]
    private Task SaveProfile() => ExecuteAsync(async () =>
    {
        var updated = await Api.PutAsync<UserInfoDto>("api/auth/me", new UpdateMyProfileRequest
        {
            Phone = string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim(),
            FirstName = CanEditName ? FirstName.Trim() : null,
            LastName = CanEditName ? LastName.Trim() : null
        });
        User = updated;
        Session.UpdateUser(updated);
    }, "Profil enregistré.");

    [RelayCommand]
    private async Task ChangePassword()
    {
        PasswordError = null;
        if (NewPassword != ConfirmPassword)
        {
            PasswordError = "Les deux nouveaux mots de passe ne correspondent pas.";
            return;
        }
        var ok = await ExecuteAsync(async () =>
        {
            var auth = await Api.PostAsync<AuthResponse>("api/auth/change-password", new ChangePasswordRequest
            {
                CurrentPassword = CurrentPassword, NewPassword = NewPassword, ConfirmPassword = ConfirmPassword
            });
            // Le serveur révoque les anciens jetons : on conserve la session avec le nouveau.
            Session.Renew(auth);
        }, "Mot de passe modifié. Vos autres sessions ont été déconnectées.", inlineError: true);
        if (ok) CurrentPassword = NewPassword = ConfirmPassword = "";
        else PasswordError = ErrorMessage;
    }
}
