using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;

namespace ITBS.Desktop.ViewModels.Common;

public class EventBlock
{
    public required CalendarEventDto Event { get; init; }
    public double Top { get; init; }
    public double Height { get; init; }
    public int Lane { get; set; }
    public int LaneCount { get; set; } = 1;
    public bool IsUnavailability => Event.Kind != "Formation";
}

public class DayColumn
{
    public DateTime Date { get; init; }
    public string Header => Date.ToString("ddd dd/MM", CultureInfo.GetCultureInfo("fr-FR"));
    public bool IsToday => Date.Date == DateTime.Today;
    public List<EventBlock> Events { get; init; } = new();
}

public class MonthCell
{
    public DateTime Date { get; init; }
    public bool IsCurrentMonth { get; init; }
    public bool IsToday => Date.Date == DateTime.Today;
    public bool IsSunday => Date.DayOfWeek == DayOfWeek.Sunday;
    public List<CalendarEventDto> Visible { get; init; } = new();
    public int MoreCount { get; init; }
    public string MoreLabel => MoreCount > 0 ? $"+ {MoreCount} autre(s)" : "";
}

/// <summary>
/// Calendrier hebdomadaire / mensuel. Les événements sont calculés par le serveur à partir des
/// séances planifiées (aucune copie par étudiant).
/// </summary>
public partial class CalendarViewModel : PageViewModel
{
    public const int FirstHour = 8;
    public const int LastHour = 19;
    public const double HourHeight = 56;
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private List<CalendarEventDto> _events = new();

    public CalendarViewModel()
    {
        Title = Session.IsStudent || Session.IsTeacher ? "Mon calendrier" : "Calendrier des formations";
        _anchor = StartOfWeek(DateTime.Today);
        Hours = Enumerable.Range(FirstHour, LastHour - FirstHour).Select(h => $"{h:00}:00").ToList();
    }

    public List<string> Hours { get; }
    public double DayHeight => (LastHour - FirstHour) * HourHeight;
    public bool CanFilterRooms => Session.IsAdmin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeek))]
    private bool _isMonth;
    public bool IsWeek => !IsMonth;

    [ObservableProperty] private DateTime _anchor;
    [ObservableProperty] private string _rangeLabel = "";
    [ObservableProperty] private CalendarEventDto? _selected;
    [ObservableProperty] private ClassroomDto? _roomFilter;
    [ObservableProperty] private int _eventCount;

    public ObservableCollection<DayColumn> Days { get; } = new();
    public ObservableCollection<MonthCell> Cells { get; } = new();
    public ObservableCollection<ClassroomDto> Rooms { get; } = new();
    public List<string> WeekDayNames { get; } = new() { "Lun.", "Mar.", "Mer.", "Jeu.", "Ven.", "Sam.", "Dim." };

    private static DateTime StartOfWeek(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    private (DateTime From, DateTime To) Range()
    {
        if (!IsMonth) return (Anchor, Anchor.AddDays(7));
        var first = new DateTime(Anchor.Year, Anchor.Month, 1);
        var gridStart = StartOfWeek(first);
        return (gridStart, gridStart.AddDays(42));
    }

    protected override async Task OnLoadAsync()
    {
        if (Session.IsAdmin && Rooms.Count == 0)
        {
            var rooms = await Api.GetAsync<List<ClassroomDto>>("api/admin/salles?inactives=false");
            foreach (var r in rooms) Rooms.Add(r);
        }
        var (from, to) = Range();
        _events = await Api.GetAsync<List<CalendarEventDto>>(Query.Build("api/calendrier", ("du", from), ("au", to)));
        Build();
    }

    private void Build()
    {
        var events = _events.Where(e => RoomFilter is null || e.ClassroomId == RoomFilter.Id).ToList();
        EventCount = events.Count(e => e.Kind == "Formation");
        IsEmpty = false;
        Days.Clear();
        Cells.Clear();
        if (!IsMonth)
        {
            RangeLabel = $"Semaine du {Anchor:dd MMMM} au {Anchor.AddDays(5):dd MMMM yyyy}".Replace("  ", " ");
            for (var i = 0; i < 6; i++) // lundi → samedi (fermé le dimanche)
            {
                var day = Anchor.AddDays(i);
                var blocks = events.Where(e => e.StartsAt.Date == day)
                    .OrderBy(e => e.StartsAt)
                    .Select(e => new EventBlock
                    {
                        Event = e,
                        Top = Math.Max(0, (e.StartsAt.TimeOfDay.TotalHours - FirstHour) * HourHeight),
                        Height = Math.Max(26, (Math.Min(e.EndsAt.TimeOfDay.TotalHours, LastHour) - Math.Max(e.StartsAt.TimeOfDay.TotalHours, FirstHour)) * HourHeight - 2)
                    }).ToList();
                AssignLanes(blocks);
                Days.Add(new DayColumn { Date = day, Events = blocks });
            }
        }
        else
        {
            RangeLabel = Fr.TextInfo.ToTitleCase(Anchor.ToString("MMMM yyyy", Fr));
            var (from, _) = Range();
            for (var i = 0; i < 42; i++)
            {
                var day = from.AddDays(i);
                var dayEvents = events.Where(e => e.StartsAt.Date == day).OrderBy(e => e.StartsAt).ToList();
                Cells.Add(new MonthCell
                {
                    Date = day, IsCurrentMonth = day.Month == Anchor.Month,
                    Visible = dayEvents.Take(3).ToList(), MoreCount = Math.Max(0, dayEvents.Count - 3)
                });
            }
        }
    }

    /// <summary>Répartit les événements qui se chevauchent côte à côte.</summary>
    private static void AssignLanes(List<EventBlock> blocks)
    {
        var cluster = new List<EventBlock>();
        var laneEnds = new List<DateTime>();
        DateTime clusterEnd = DateTime.MinValue;
        void Flush()
        {
            foreach (var b in cluster) b.LaneCount = laneEnds.Count;
            cluster.Clear();
            laneEnds.Clear();
        }
        foreach (var b in blocks)
        {
            if (b.Event.StartsAt >= clusterEnd) Flush();
            var lane = laneEnds.FindIndex(end => end <= b.Event.StartsAt);
            if (lane < 0) { laneEnds.Add(b.Event.EndsAt); lane = laneEnds.Count - 1; }
            else laneEnds[lane] = b.Event.EndsAt;
            b.Lane = lane;
            cluster.Add(b);
            if (b.Event.EndsAt > clusterEnd) clusterEnd = b.Event.EndsAt;
        }
        Flush();
    }

    partial void OnRoomFilterChanged(ClassroomDto? value) => Build();

    [RelayCommand]
    private Task ShowWeek()
    {
        if (!IsMonth) return Task.CompletedTask;
        IsMonth = false;
        Anchor = StartOfWeek(Anchor.Month == DateTime.Today.Month && Anchor.Year == DateTime.Today.Year ? DateTime.Today : Anchor);
        return LoadAsync(true);
    }

    [RelayCommand]
    private Task ShowMonth()
    {
        if (IsMonth) return Task.CompletedTask;
        IsMonth = true;
        var reference = Anchor.AddDays(3);
        Anchor = new DateTime(reference.Year, reference.Month, 1);
        return LoadAsync(true);
    }

    [RelayCommand]
    private Task Previous()
    {
        Anchor = IsMonth ? Anchor.AddMonths(-1) : Anchor.AddDays(-7);
        return LoadAsync(true);
    }

    [RelayCommand]
    private Task Next()
    {
        Anchor = IsMonth ? Anchor.AddMonths(1) : Anchor.AddDays(7);
        return LoadAsync(true);
    }

    [RelayCommand]
    private Task Today()
    {
        Anchor = IsMonth ? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1) : StartOfWeek(DateTime.Today);
        return LoadAsync(true);
    }

    [RelayCommand]
    private void SelectEvent(CalendarEventDto? e) => Selected = e;

    [RelayCommand]
    private void OpenDay(MonthCell cell)
    {
        IsMonth = false;
        Anchor = StartOfWeek(cell.Date);
        _ = LoadAsync(true);
    }

    [RelayCommand]
    private Task ExportIcs() => ExecuteAsync(async () =>
    {
        var (from, to) = IsMonth ? Range() : (Anchor.AddMonths(-1), Anchor.AddMonths(6));
        var file = await Api.DownloadAsync(Query.Build("api/calendrier/export.ics", ("du", from), ("au", to)), "itbs-formations.ics");
        var path = await Dialogs.SaveFileAsync(file, "Calendrier iCalendar (*.ics)|*.ics");
        if (path is not null) Dialogs.Toast("Calendrier exporté : importez le fichier .ics dans Outlook ou Google Agenda.");
    });
}
