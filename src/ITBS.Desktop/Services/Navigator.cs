using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop.Services;

public record Breadcrumb(string Title, int Depth, bool IsLast);

/// <summary>Navigation entre les pages de l'espace connecté, avec pile de retour et fil d'Ariane.</summary>
public partial class Navigator : ObservableObject
{
    private readonly IServiceProvider _services;
    private readonly List<PageViewModel> _stack = new();

    public Navigator(IServiceProvider services) => _services = services;

    [ObservableProperty] private PageViewModel? _current;
    public ObservableCollection<Breadcrumb> Breadcrumbs { get; } = new();
    public bool CanGoBack => _stack.Count > 1;

    /// <summary>Ouvre une page de premier niveau (menu latéral) : la pile est réinitialisée.</summary>
    public Task NavigateRootAsync<T>(object? parameter = null) where T : PageViewModel => NavigateRootAsync(typeof(T), parameter);

    public Task NavigateRootAsync(Type pageType, object? parameter = null)
    {
        foreach (var p in _stack) p.OnLeaving();
        _stack.Clear();
        return PushAsync(pageType, parameter);
    }

    /// <summary>Type de la page racine (sert à surligner l'entrée du menu).</summary>
    public Type? RootType => _stack.Count > 0 ? _stack[0].GetType() : null;

    /// <summary>Ouvre une page de détail au-dessus de la page courante.</summary>
    public Task NavigateAsync<T>(object? parameter = null) where T : PageViewModel => PushAsync(typeof(T), parameter);

    public async Task GoBackAsync()
    {
        if (_stack.Count <= 1) return;
        var leaving = _stack[^1];
        leaving.OnLeaving();
        _stack.RemoveAt(_stack.Count - 1);
        await ShowAsync(_stack[^1], refresh: true);
    }

    [RelayCommand]
    private async Task GoToDepth(int depth)
    {
        while (_stack.Count > depth + 1)
        {
            _stack[^1].OnLeaving();
            _stack.RemoveAt(_stack.Count - 1);
        }
        if (_stack.Count > 0) await ShowAsync(_stack[^1], refresh: true);
    }

    public void Reset()
    {
        foreach (var p in _stack) p.OnLeaving();
        _stack.Clear();
        Current = null;
        Breadcrumbs.Clear();
        OnPropertyChanged(nameof(CanGoBack));
    }

    private async Task PushAsync(Type type, object? parameter)
    {
        var page = (PageViewModel)_services.GetRequiredService(type);
        page.Parameter = parameter;
        _stack.Add(page);
        await ShowAsync(page, refresh: false);
    }

    private async Task ShowAsync(PageViewModel page, bool refresh)
    {
        Current = page;
        Breadcrumbs.Clear();
        for (var i = 0; i < _stack.Count; i++)
            Breadcrumbs.Add(new Breadcrumb(_stack[i].Title, i, i == _stack.Count - 1));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(RootType));
        await page.LoadAsync(refresh);
        // Le titre peut dépendre des données chargées (ex. nom de l'étudiant).
        if (Breadcrumbs.Count > 0 && ReferenceEquals(Current, page))
            Breadcrumbs[^1] = new Breadcrumb(page.Title, _stack.Count - 1, true);
    }
}
