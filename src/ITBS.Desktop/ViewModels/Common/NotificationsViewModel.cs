using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop.ViewModels.Common;

public partial class NotificationsViewModel : PageViewModel
{
    private readonly NotificationCenter _center = App.Services.GetRequiredService<NotificationCenter>();

    public NotificationsViewModel() => Title = "Notifications";

    public ObservableCollection<NotificationDto> Items { get; } = new();

    [ObservableProperty] private bool _unreadOnly;
    [ObservableProperty] private int _unreadCount;
    [ObservableProperty] private int _totalCount;

    protected override async Task OnLoadAsync()
    {
        var summary = await Api.GetAsync<NotificationSummaryDto>(Query.Build("api/notifications", ("nonLues", UnreadOnly), ("nombre", 200)));
        Items.Clear();
        foreach (var n in summary.Items) Items.Add(n);
        UnreadCount = summary.UnreadCount;
        TotalCount = summary.TotalCount;
        IsEmpty = Items.Count == 0;
    }

    partial void OnUnreadOnlyChanged(bool value) => _ = LoadAsync(true);

    [RelayCommand]
    private async Task Open(NotificationDto n)
    {
        if (!n.IsRead) await ExecuteAsync(() => _center.MarkReadAsync(n));
        await ViewModels.NotificationRouter.OpenAsync(n);
    }

    [RelayCommand]
    private async Task MarkRead(NotificationDto n)
    {
        if (await ExecuteAsync(() => _center.MarkReadAsync(n))) await LoadAsync(true);
    }

    [RelayCommand]
    private async Task MarkAllRead()
    {
        if (await ExecuteAsync(() => _center.MarkAllReadAsync(), "Toutes les notifications sont marquées comme lues."))
            await LoadAsync(true);
    }

    [RelayCommand]
    private async Task Delete(NotificationDto n)
    {
        if (!await Dialogs.ConfirmAsync("Supprimer la notification", $"Supprimer « {n.Title} » ?", "Supprimer", danger: true)) return;
        if (await ExecuteAsync(() => Api.DeleteAsync($"api/notifications/{n.Id}"), "Notification supprimée."))
        {
            await _center.RefreshAsync();
            await LoadAsync(true);
        }
    }
}
