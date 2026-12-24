using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Localization;
using ITBS.Desktop.Services;
using ITBS.Desktop.ViewModels.Admin;
using ITBS.Desktop.ViewModels.Common;
using ITBS.Desktop.ViewModels.Student;
using ITBS.Desktop.ViewModels.Teacher;
using MaterialDesignThemes.Wpf;

namespace ITBS.Desktop.ViewModels;

public partial class NavItem : ObservableObject
{
    public NavItem(string label, PackIconKind icon, Type pageType, string automationId, object? parameter = null)
    {
        Label = label; Icon = icon; PageType = pageType; AutomationId = automationId; Parameter = parameter;
    }
    public string Label { get; }
    public PackIconKind Icon { get; }
    public Type PageType { get; }
    public object? Parameter { get; }
    public string AutomationId { get; }
    [ObservableProperty] private bool _isSelected;
}

/// <summary>Coquille de l'espace connecté : menu selon le rôle, barre supérieure, fil d'Ariane, notifications.</summary>
public partial class ShellViewModel : ViewModelBase
{
    public ShellViewModel(Navigator navigator, SessionState session, NotificationCenter notifications)
    {
        Navigator = navigator;
        SessionInfo = session;
        Notifications = notifications;
        navigator.PropertyChanged += OnNavigatorChanged;
    }

    public Navigator Navigator { get; }
    public SessionState SessionInfo { get; }
    public NotificationCenter Notifications { get; }
    public ObservableCollection<NavItem> Items { get; } = new();

    [ObservableProperty] private bool _isNotificationsOpen;

    public string AppName => Loc.Get("AppName");

    public async Task StartAsync()
    {
        BuildMenu();
        var first = Items.FirstOrDefault();
        if (first is not null) await Navigator.NavigateRootAsync(first.PageType, first.Parameter);
    }

    private void BuildMenu()
    {
        Items.Clear();
        NavItem Item(string key, PackIconKind icon, Type page, string id) => new(Loc.Get(key), icon, page, id);
        switch (SessionInfo.User?.Role)
        {
            case UserRole.Student:
                Items.Add(Item("Menu_Dashboard", PackIconKind.ViewDashboardOutline, typeof(StudentDashboardViewModel), "NavDashboard"));
                Items.Add(Item("Menu_MyApplication", PackIconKind.FileDocumentEditOutline, typeof(ApplicationWizardViewModel), "NavMyApplication"));
                Items.Add(Item("Menu_Tracking", PackIconKind.TimelineCheckOutline, typeof(ApplicationTrackingViewModel), "NavTracking"));
                Items.Add(Item("Menu_MyCalendar", PackIconKind.CalendarMonthOutline, typeof(CalendarViewModel), "NavCalendar"));
                break;
            case UserRole.Teacher:
                Items.Add(Item("Menu_Dashboard", PackIconKind.ViewDashboardOutline, typeof(TeacherDashboardViewModel), "NavDashboard"));
                Items.Add(Item("Menu_MyRequests", PackIconKind.ClipboardTextOutline, typeof(MyRequestsViewModel), "NavMyRequests"));
                Items.Add(Item("Menu_NewRequest", PackIconKind.CalendarPlus, typeof(RequestEditorViewModel), "NavNewRequest"));
                Items.Add(Item("Menu_MyCalendar", PackIconKind.CalendarMonthOutline, typeof(CalendarViewModel), "NavCalendar"));
                break;
            case UserRole.Admin:
            case UserRole.SuperAdmin:
                Items.Add(Item("Menu_Dashboard", PackIconKind.ViewDashboardOutline, typeof(AdminDashboardViewModel), "NavDashboard"));
                Items.Add(Item("Menu_Applications", PackIconKind.FolderAccountOutline, typeof(ApplicationsViewModel), "NavApplications"));
                Items.Add(Item("Menu_TrainingRequests", PackIconKind.ClipboardTextClockOutline, typeof(TrainingRequestsAdminViewModel), "NavTrainingRequests"));
                Items.Add(Item("Menu_Sessions", PackIconKind.CalendarCheckOutline, typeof(SessionsViewModel), "NavSessions"));
                Items.Add(Item("Menu_Classrooms", PackIconKind.DoorOpen, typeof(ClassroomsViewModel), "NavClassrooms"));
                Items.Add(Item("Menu_Calendar", PackIconKind.CalendarMonthOutline, typeof(CalendarViewModel), "NavCalendar"));
                Items.Add(Item("Menu_Settings", PackIconKind.CogOutline, typeof(SettingsViewModel), "NavSettings"));
                if (SessionInfo.IsSuperAdmin)
                    Items.Add(Item("Menu_Users", PackIconKind.AccountGroupOutline, typeof(UsersViewModel), "NavUsers"));
                break;
        }
        Items.Add(Item("Menu_Notifications", PackIconKind.BellOutline, typeof(NotificationsViewModel), "NavNotifications"));
        Items.Add(Item("Menu_Profile", PackIconKind.AccountCircleOutline, typeof(ProfileViewModel), "NavProfile"));
    }

    private void OnNavigatorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Navigator.RootType)) return;
        foreach (var item in Items) item.IsSelected = item.PageType == Navigator.RootType;
    }

    [RelayCommand]
    private Task Select(NavItem item) => Navigator.NavigateRootAsync(item.PageType, item.Parameter);

    [RelayCommand]
    private async Task ToggleNotifications()
    {
        IsNotificationsOpen = !IsNotificationsOpen;
        if (IsNotificationsOpen) await Notifications.RefreshAsync();
    }

    [RelayCommand]
    private async Task OpenNotification(NotificationDto n)
    {
        IsNotificationsOpen = false;
        await ExecuteAsync(() => Notifications.MarkReadAsync(n));
        await NotificationRouter.OpenAsync(n);
    }

    [RelayCommand]
    private Task MarkAllRead() => ExecuteAsync(() => Notifications.MarkAllReadAsync(), "Toutes les notifications sont marquées comme lues.");

    [RelayCommand]
    private Task ViewAllNotifications()
    {
        IsNotificationsOpen = false;
        return Navigator.NavigateRootAsync<NotificationsViewModel>();
    }

    [RelayCommand]
    private Task OpenProfile() => Navigator.NavigateRootAsync<ProfileViewModel>();

    [RelayCommand]
    private async Task Logout()
    {
        if (await Dialogs.ConfirmAsync("Déconnexion", "Voulez-vous vraiment vous déconnecter ?", "Se déconnecter"))
            SessionInfo.Logout();
    }
}

/// <summary>Ouvre l'écran lié à une notification (dossier, demande de formation, séance).</summary>
public static class NotificationRouter
{
    public static Task OpenAsync(NotificationDto n)
    {
        var nav = ViewModelLocator.Navigator;
        var session = ViewModelLocator.Session;
        return (n.RelatedEntityType, session.User?.Role) switch
        {
            ("Application", UserRole.Student) => nav.NavigateRootAsync<ApplicationTrackingViewModel>(),
            ("Application", UserRole.Admin or UserRole.SuperAdmin) when n.RelatedEntityId is { } id => nav.NavigateRootAsync<ApplicationReviewViewModel>(id),
            ("TrainingRequest", UserRole.Teacher) => nav.NavigateRootAsync<MyRequestsViewModel>(n.RelatedEntityId),
            ("TrainingRequest", UserRole.Admin or UserRole.SuperAdmin) => nav.NavigateRootAsync<TrainingRequestsAdminViewModel>(n.RelatedEntityId),
            ("TrainingSession", _) => nav.NavigateRootAsync<CalendarViewModel>(),
            _ => nav.NavigateRootAsync<NotificationsViewModel>()
        };
    }
}

public static class ViewModelLocator
{
    public static Navigator Navigator => (Navigator)App.Services.GetService(typeof(Navigator))!;
    public static SessionState Session => (SessionState)App.Services.GetService(typeof(SessionState))!;
}
