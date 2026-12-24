using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    protected static DialogService Dialogs => App.Services.GetRequiredService<DialogService>();
    protected static ApiClient Api => App.Services.GetRequiredService<ApiClient>();
    protected static Navigator Nav => App.Services.GetRequiredService<Navigator>();
    protected static SessionState Session => App.Services.GetRequiredService<SessionState>();

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _errorMessage;

    /// <summary>
    /// Exécute une action utilisateur : indicateur d'activité, puis message de succès uniquement si
    /// le serveur a confirmé l'opération ; toute erreur est affichée (jamais ignorée).
    /// </summary>
    protected async Task<bool> ExecuteAsync(Func<Task> action, string? successMessage = null, bool inlineError = false)
    {
        if (IsBusy) return false;
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await action();
            if (successMessage is not null) Dialogs.Toast(successMessage);
            return true;
        }
        catch (ApiException ex)
        {
            if (ex.Status == System.Net.HttpStatusCode.Unauthorized && !Session.IsAuthenticated) return false;
            if (inlineError) ErrorMessage = ex.FullMessage;
            else await Dialogs.ShowErrorAsync("Action impossible", ex.FullMessage);
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, GetType().Name);
            var message = "Une erreur inattendue est survenue : " + ex.Message;
            if (inlineError) ErrorMessage = message;
            else await Dialogs.ShowErrorAsync("Erreur inattendue", message + "\n\nLe détail a été enregistré dans le journal de l'application.");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>Page de l'espace connecté : gère les états chargement / vide / erreur.</summary>
public abstract partial class PageViewModel : ViewModelBase
{
    public object? Parameter { get; set; }

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _loadError;
    [ObservableProperty] private bool _isEmpty;

    private bool _loaded;

    public async Task LoadAsync(bool refresh)
    {
        if (_loaded && !refresh) return;
        IsLoading = true;
        LoadError = null;
        try
        {
            await OnLoadAsync();
            _loaded = true;
        }
        catch (ApiException ex)
        {
            LoadError = ex.FullMessage;
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, GetType().Name + ".Load");
            LoadError = "Le chargement a échoué : " + ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    protected abstract Task OnLoadAsync();

    [RelayCommand]
    private Task Reload() => LoadAsync(true);

    [RelayCommand]
    private Task Back() => Nav.GoBackAsync();

    public virtual void OnLeaving() { }
}

/// <summary>Élément sélectionnable (listes à cocher : groupes, niveaux, pièces…).</summary>
public partial class Selectable<T> : ObservableObject
{
    public Selectable(T item, bool isSelected = false)
    {
        Item = item;
        _isSelected = isSelected;
    }

    public T Item { get; }
    [ObservableProperty] private bool _isSelected;
}

public record Option<T>(T Value, string Label)
{
    public override string ToString() => Label;
}
