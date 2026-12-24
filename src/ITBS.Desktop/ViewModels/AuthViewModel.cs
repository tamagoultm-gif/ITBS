using System.Text.RegularExpressions;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;

namespace ITBS.Desktop.ViewModels;

public enum AuthMode { Login, Register, Verify, Forgot, Reset }

/// <summary>Connexion, création de compte étudiant avec OTP, mot de passe oublié (BF-E1, BF-E2).</summary>
public partial class AuthViewModel : ViewModelBase
{
    private readonly DispatcherTimer _resendTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public AuthViewModel()
    {
        _resendTimer.Tick += (_, _) =>
        {
            if (ResendCountdown > 0) ResendCountdown--;
            if (ResendCountdown == 0) _resendTimer.Stop();
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLogin), nameof(IsRegister), nameof(IsVerify), nameof(IsForgot), nameof(IsReset), nameof(Heading), nameof(SubHeading))]
    private AuthMode _mode = AuthMode.Login;

    public bool IsLogin => Mode == AuthMode.Login;
    public bool IsRegister => Mode == AuthMode.Register;
    public bool IsVerify => Mode == AuthMode.Verify;
    public bool IsForgot => Mode == AuthMode.Forgot;
    public bool IsReset => Mode == AuthMode.Reset;

    public string Heading => Mode switch
    {
        AuthMode.Register => "Créer mon compte étudiant",
        AuthMode.Verify => "Vérification du compte",
        AuthMode.Forgot => "Mot de passe oublié",
        AuthMode.Reset => "Nouveau mot de passe",
        _ => "Connexion"
    };

    public string SubHeading => Mode switch
    {
        AuthMode.Register => "Renseignez votre numéro CIN et vos coordonnées. Un code de vérification vous sera envoyé.",
        AuthMode.Verify => "Saisissez le code à 6 chiffres reçu pour activer votre compte.",
        AuthMode.Forgot => "Indiquez votre e-mail ou votre numéro CIN : un code de réinitialisation vous sera envoyé.",
        AuthMode.Reset => "Saisissez le code reçu puis choisissez un nouveau mot de passe.",
        _ => "Accédez à votre espace avec votre e-mail ou votre numéro CIN."
    };

    [ObservableProperty] private string? _infoMessage;

    // ---- Connexion
    [ObservableProperty] private string _identifier = "";
    [ObservableProperty] private string _password = "";

    // ---- Inscription
    [ObservableProperty] private string _cin = "";
    [ObservableProperty] private string _firstName = "";
    [ObservableProperty] private string _lastName = "";
    [ObservableProperty] private string _email = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _newPassword = "";
    [ObservableProperty] private string _confirmPassword = "";
    [ObservableProperty] private bool _useSms;

    // ---- OTP
    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string? _otpDestination;
    [ObservableProperty] private string? _developmentCode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResend), nameof(ResendLabel))]
    private int _resendCountdown;

    public bool CanResend => ResendCountdown == 0;
    public string ResendLabel => ResendCountdown > 0 ? $"Renvoyer le code ({ResendCountdown} s)" : "Renvoyer le code";

    public void ShowLogin(string? message)
    {
        Password = "";
        Code = "";
        ErrorMessage = message;
        InfoMessage = null;
        Mode = AuthMode.Login;
    }

    [RelayCommand]
    private void SwitchTo(AuthMode mode)
    {
        ErrorMessage = null;
        InfoMessage = null;
        if (mode == AuthMode.Forgot && string.IsNullOrWhiteSpace(Identifier) && !string.IsNullOrWhiteSpace(Email)) Identifier = Email;
        Mode = mode;
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (string.IsNullOrWhiteSpace(Identifier) || string.IsNullOrEmpty(Password))
        {
            ErrorMessage = "Saisissez votre identifiant et votre mot de passe.";
            return;
        }
        ApiException? notVerified = null;
        await ExecuteAsync(async () =>
        {
            try
            {
                var auth = await Api.PostAsync<AuthResponse>("api/auth/login", new LoginRequest { Identifier = Identifier.Trim(), Password = Password });
                Password = "";
                Session.Start(auth);
            }
            catch (ApiException ex) when (ex.Code == "COMPTE_NON_VERIFIE")
            {
                notVerified = ex;
            }
        }, inlineError: true);
        if (notVerified is not null)
        {
            Mode = AuthMode.Verify;
            OtpDestination = null;
            InfoMessage = notVerified.Message + " Utilisez « Renvoyer le code » si vous ne l'avez plus.";
        }
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        var problems = new List<string>();
        if (!Regex.IsMatch(Cin.Trim(), @"^\d{8}$")) problems.Add("Le numéro CIN doit comporter exactement 8 chiffres.");
        if (string.IsNullOrWhiteSpace(FirstName) || string.IsNullOrWhiteSpace(LastName)) problems.Add("Le nom et le prénom sont obligatoires.");
        if (string.IsNullOrWhiteSpace(Email) && string.IsNullOrWhiteSpace(Phone)) problems.Add("Indiquez au moins un e-mail ou un numéro de téléphone.");
        if (UseSms && string.IsNullOrWhiteSpace(Phone)) problems.Add("Un numéro de téléphone est nécessaire pour recevoir le code par SMS.");
        if (!UseSms && string.IsNullOrWhiteSpace(Email)) problems.Add("Une adresse e-mail est nécessaire pour recevoir le code par e-mail.");
        if (NewPassword != ConfirmPassword) problems.Add("Les deux mots de passe ne correspondent pas.");
        if (problems.Count > 0)
        {
            ErrorMessage = string.Join(Environment.NewLine, problems);
            return;
        }

        await ExecuteAsync(async () =>
        {
            var sent = await Api.PostAsync<OtpSentResponse>("api/auth/register", new RegisterRequest
            {
                Cin = Cin.Trim(), FirstName = FirstName.Trim(), LastName = LastName.Trim(),
                Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
                Phone = string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim(),
                Password = NewPassword, ConfirmPassword = ConfirmPassword,
                OtpChannel = UseSms ? OtpChannel.Sms : OtpChannel.Email
            });
            Identifier = Cin.Trim();
            NewPassword = ConfirmPassword = "";
            ShowOtp(sent);
            Mode = AuthMode.Verify;
        }, inlineError: true);
    }

    [RelayCommand]
    private async Task VerifyAsync()
    {
        if (!Regex.IsMatch(Code.Trim(), @"^\d{6}$"))
        {
            ErrorMessage = "Le code de vérification comporte 6 chiffres.";
            return;
        }
        await ExecuteAsync(async () =>
        {
            var auth = await Api.PostAsync<AuthResponse>("api/auth/verify", new VerifyOtpRequest { Identifier = Identifier.Trim(), Code = Code.Trim() });
            Code = "";
            DevelopmentCode = null;
            Session.Start(auth);
        }, inlineError: true);
    }

    [RelayCommand]
    private async Task ResendAsync()
    {
        if (!CanResend) return;
        await ExecuteAsync(async () =>
        {
            var sent = await Api.PostAsync<OtpSentResponse>("api/auth/resend-otp", new ResendOtpRequest { Identifier = Identifier.Trim() });
            ShowOtp(sent);
        }, inlineError: true);
    }

    [RelayCommand]
    private async Task ForgotAsync()
    {
        if (string.IsNullOrWhiteSpace(Identifier))
        {
            ErrorMessage = "Indiquez votre e-mail ou votre numéro CIN.";
            return;
        }
        await ExecuteAsync(async () =>
        {
            var sent = await Api.PostAsync<OtpSentResponse>("api/auth/forgot-password", new ForgotPasswordRequest { Identifier = Identifier.Trim() });
            ShowOtp(sent);
            Mode = AuthMode.Reset;
        }, inlineError: true);
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        if (NewPassword != ConfirmPassword)
        {
            ErrorMessage = "Les deux mots de passe ne correspondent pas.";
            return;
        }
        var ok = await ExecuteAsync(async () =>
        {
            await Api.PostAsync("api/auth/reset-password", new ResetPasswordRequest
            {
                Identifier = Identifier.Trim(), Code = Code.Trim(), NewPassword = NewPassword, ConfirmPassword = ConfirmPassword
            });
        }, inlineError: true);
        if (ok)
        {
            NewPassword = ConfirmPassword = Code = "";
            DevelopmentCode = null;
            ShowLogin(null);
            InfoMessage = "Votre mot de passe a été modifié. Connectez-vous avec le nouveau mot de passe.";
        }
    }

    private void ShowOtp(OtpSentResponse sent)
    {
        OtpDestination = sent.MaskedDestination;
        DevelopmentCode = sent.DevelopmentCode;
        InfoMessage = sent.Message;
        ResendCountdown = 30;
        _resendTimer.Start();
    }
}
