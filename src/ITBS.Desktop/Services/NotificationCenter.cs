using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ITBS.Contracts;

namespace ITBS.Desktop.Services;

/// <summary>Centre de notifications de la barre supérieure : compteur non lu actualisé périodiquement.</summary>
public partial class NotificationCenter : ObservableObject
{
    private readonly ApiClient _api;
    private readonly SessionState _session;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(45) };

    public NotificationCenter(ApiClient api, SessionState session)
    {
        _api = api;
        _session = session;
        _timer.Tick += async (_, _) => await RefreshAsync();
        _session.Started += async (_, _) => { _timer.Start(); await RefreshAsync(); };
        _session.Ended += (_, _) => { _timer.Stop(); UnreadCount = 0; Latest.Clear(); };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread), nameof(BadgeText))]
    private int _unreadCount;

    [ObservableProperty] private string? _error;

    public bool HasUnread => UnreadCount > 0;
    public string BadgeText => UnreadCount > 99 ? "99+" : UnreadCount.ToString();
    public ObservableCollection<NotificationDto> Latest { get; } = new();

    /// <summary>Déclenché quand de nouvelles notifications arrivent (pour rafraîchir la page ouverte).</summary>
    public event EventHandler? Changed;

    public async Task RefreshAsync()
    {
        if (!_session.IsAuthenticated) return;
        try
        {
            var summary = await _api.GetAsync<NotificationSummaryDto>("api/notifications?nombre=8");
            var previous = UnreadCount;
            UnreadCount = summary.UnreadCount;
            Latest.Clear();
            foreach (var n in summary.Items) Latest.Add(n);
            Error = null;
            if (summary.UnreadCount != previous) Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (ApiException ex)
        {
            // Erreur réseau ponctuelle : affichée dans le panneau, nouvelle tentative au prochain cycle.
            Error = ex.Message;
            AppLog.Info("Actualisation des notifications impossible : " + ex.Message);
        }
    }

    public async Task MarkReadAsync(NotificationDto n)
    {
        if (n.IsRead) return;
        await _api.PostAsync($"api/notifications/{n.Id}/lue");
        await RefreshAsync();
    }

    public async Task MarkAllReadAsync()
    {
        await _api.PostAsync<int>("api/notifications/tout-lu");
        await RefreshAsync();
    }
}
