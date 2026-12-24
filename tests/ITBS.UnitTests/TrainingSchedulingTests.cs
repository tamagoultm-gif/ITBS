using ITBS.Application.Services;
using ITBS.Contracts;
using ITBS.Domain.Rules;
using ITBS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ITBS.UnitTests;

/// <summary>Règles de planification RG1 à RG6 (§5.5) et calendriers calculés (§3.7).</summary>
public class TrainingSchedulingTests : IAsyncLifetime
{
    private TestHost _host = null!;
    public async Task InitializeAsync() => _host = await TestHost.CreateAsync();
    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static readonly DateTime D3 = SeedData.NextWorkday(TestHost.Now.Date.AddDays(3));
    private static readonly DateTime D12 = SeedData.NextWorkday(TestHost.Now.Date.AddDays(12));

    private async Task<int> CreateRequestAsync(string teacherEmail, string title, DateTime start, int participants, params string[] groups)
    {
        var teacher = await _host.UserIdAsync(teacherEmail);
        var groupIds = new List<int>();
        foreach (var g in groups) groupIds.Add((await _host.GroupAsync(g)).Id);
        var dto = await _host.RunAsync<TrainingService, TrainingRequestDto>(s => s.CreateAsync(teacher, new TrainingRequestSaveRequest
        {
            Title = title, Description = "Séance de test", RequestedStart = start, DurationMinutes = 120,
            ParticipantCount = participants, GroupIds = groupIds, NeedsProjector = true
        }));
        Assert.Equal(TrainingRequestStatus.EnAttente, dto.Status);
        return dto.Id;
    }

    private async Task<TrainingRequestDto> AcceptAsync(int requestId, int roomId, int? slotId = null)
    {
        var admin = await _host.AdminIdAsync();
        return await _host.RunAsync<TrainingService, TrainingRequestDto>(s =>
            s.AcceptAsync(admin, requestId, new AcceptTrainingRequest { ClassroomId = roomId, SlotId = slotId }));
    }

    [Fact]
    public async Task RG4_request_less_than_48h_ahead_is_refused()
    {
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateRequestAsync("enseignant@itbs.tn", "Trop tard", TestHost.Now.Date.AddDays(1).AddHours(10), 10, "GLSI-L3-A"));
        Assert.Equal("RG4_DELAI", ex.Code);
    }

    [Fact]
    public async Task RG4_lead_time_is_configurable()
    {
        await _host.RunAsync<SettingsService>(async s =>
        {
            var settings = await s.GetAsync();
            settings.MinimumLeadHours = 24;
            await s.SaveAsync(settings);
        });
        var tomorrow = SeedData.NextWorkday(TestHost.Now.Date.AddDays(2)).AddHours(11);
        var id = await CreateRequestAsync("enseignant@itbs.tn", "Délai réduit", tomorrow, 10, "GLSI-L3-A");
        Assert.True(id > 0);
    }

    [Fact]
    public async Task Sessions_outside_opening_hours_are_refused()
    {
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateRequestAsync("enseignant@itbs.tn", "Trop tard le soir", D12.AddHours(18), 10, "GLSI-L3-A"));
        Assert.Equal("HORS_HORAIRES", ex.Code);
    }

    [Fact]
    public async Task RG1_room_cannot_be_double_booked()
    {
        // L'atelier Git occupe B201 le jour J+3 de 9h à 11h.
        var b201 = await _host.RoomAsync("B201");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Excel avancé", D3.AddHours(10), 15, "LIG-L1-A");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => AcceptAsync(id, b201.Id));
        Assert.Equal("RG1_SALLE_OCCUPEE", ex.Code);
        Assert.Equal(TrainingRequestStatus.EnAttente, (await _host.RequestByTitleAsync("Excel avancé")).Status);
    }

    [Fact]
    public async Task Adjacent_bookings_in_the_same_room_are_allowed()
    {
        var b201 = await _host.RoomAsync("B201");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Excel avancé", D3.AddHours(11), 15, "LIG-L1-A");
        var accepted = await AcceptAsync(id, b201.Id);
        Assert.Equal(TrainingRequestStatus.Planifiee, accepted.Status);
    }

    [Fact]
    public async Task RG2_room_capacity_must_cover_participants()
    {
        var a103 = await _host.RoomAsync("A103"); // 25 places, sans projecteur
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Gestion de projet", D12.AddHours(9), 30, "LIG-L1-A");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => AcceptAsync(id, a103.Id));
        Assert.Equal("RG2_CAPACITE", ex.Code);
    }

    [Fact]
    public async Task RG2_request_larger_than_every_room_is_refused_at_creation()
    {
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateRequestAsync("n.zouari@itbs.tn", "Conférence géante", D12.AddHours(9), 500, "LIG-L1-A"));
        Assert.Equal("RG2_CAPACITE", ex.Code);
    }

    [Fact]
    public async Task RG3_group_cannot_attend_two_overlapping_sessions()
    {
        // La demande Python (GLSI-L2-A, J+3 9h30) chevauche l'atelier Git du même groupe.
        var python = await _host.RequestByTitleAsync("Python");
        var b202 = await _host.RoomAsync("B202"); // salle libre et équipée : seul RG3 bloque
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => AcceptAsync(python.Id, b202.Id));
        Assert.Equal("RG3_CONFLIT", ex.Code);
        Assert.Contains("GLSI-L2-A", ex.Message);

        var availability = await _host.RunAsync<TrainingService, RequestAvailabilityDto>(s => s.GetAvailabilityAsync(python.Id));
        Assert.Contains(availability.Slots[0].Conflicts, c => c.Kind == ConflictKind.Groupe);
    }

    [Fact]
    public async Task RG3_teacher_cannot_request_overlapping_sessions()
    {
        // Karim Ben Ali anime déjà l'atelier Git à J+3 9h–11h.
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateRequestAsync("enseignant@itbs.tn", "Autre atelier", D3.AddHours(10), 10, "GLSI-L3-A"));
        Assert.Equal("RG3_CONFLIT", ex.Code);
    }

    [Fact]
    public async Task Room_unavailability_blocks_booking()
    {
        var a102 = await _host.RoomAsync("A102");
        var day = SeedData.NextWorkday(TestHost.Now.Date.AddDays(6));
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Comptabilité", day.AddHours(9), 20, "LIG-L1-A");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => AcceptAsync(id, a102.Id));
        Assert.Equal("SALLE_INDISPONIBLE", ex.Code);
    }

    [Fact]
    public async Task Available_rooms_exclude_busy_small_and_unequipped_rooms()
    {
        var rooms = await _host.RunAsync<AvailabilityService, List<ClassroomDto>>(s => s.FindAvailableRoomsAsync(new AvailableRoomsQuery
        {
            Start = D3.AddHours(9), End = D3.AddHours(11), Capacity = 20, NeedsComputers = true
        }));
        Assert.DoesNotContain(rooms, r => r.Name.StartsWith("B201"));   // occupée (RG1)
        Assert.DoesNotContain(rooms, r => r.Name.StartsWith("A1"));     // pas d'ordinateurs
        Assert.Contains(rooms, r => r.Name.StartsWith("B202"));
        Assert.All(rooms, r => Assert.True(r.Capacity >= 20));           // RG2
    }

    [Fact]
    public async Task RG6_concurrent_acceptances_book_the_room_only_once()
    {
        var b202 = await _host.RoomAsync("B202");
        var first = await CreateRequestAsync("n.zouari@itbs.tn", "Session concurrente A", D12.AddHours(14), 15, "LIG-L1-A");
        var second = await CreateRequestAsync("m.gharbi@itbs.tn", "Session concurrente B", D12.AddHours(14), 15, "MDS-M1-A");

        var results = await Task.WhenAll(
            Task.Run(() => Capture(AcceptAsync(first, b202.Id))),
            Task.Run(() => Capture(AcceptAsync(second, b202.Id))));

        Assert.Single(results, r => r is null);
        var failure = Assert.Single(results, r => r is not null);
        Assert.Equal("RG1_SALLE_OCCUPEE", Assert.IsType<BusinessRuleException>(failure).Code);

        var sessions = await _host.QueryAsync(db => db.Sessions.CountAsync(s =>
            s.ClassroomId == b202.Id && s.StartsAt == D12.AddHours(14) && s.Status == TrainingSessionStatus.Planifiee));
        Assert.Equal(1, sessions);
    }

    [Fact]
    public async Task Accepting_twice_is_refused()
    {
        var a101 = await _host.RoomAsync("A101");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Double clic", D12.AddHours(9), 15, "LIG-L1-A");
        await AcceptAsync(id, a101.Id);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => AcceptAsync(id, a101.Id));
        Assert.Equal("DEMANDE_DEJA_TRAITEE", ex.Code);
    }

    private async Task<TrainingRequestDto> ProposeAsync(int requestId, DateTime start, int roomId)
    {
        var admin = await _host.AdminIdAsync();
        return await _host.RunAsync<TrainingService, TrainingRequestDto>(s => s.ProposeSlotAsync(admin, requestId,
            new ProposeSlotRequest { StartsAt = start, EndsAt = start.AddHours(2), ClassroomId = roomId, Comment = "Salle demandée occupée" }));
    }

    [Fact]
    public async Task Admin_can_schedule_its_own_proposed_slot_without_waiting_for_the_teacher()
    {
        var a101 = await _host.RoomAsync("A101");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Excel avancé", D3.AddHours(14), 15, "LIG-L1-A");
        var proposed = await ProposeAsync(id, D12.AddHours(9), a101.Id);
        Assert.Equal(TrainingRequestStatus.CreneauPropose, proposed.Status);
        var adminSlot = proposed.Slots.Single(s => s.Origin == SlotOrigin.Administration && s.Status == SlotStatus.Propose);

        var accepted = await AcceptAsync(id, a101.Id, adminSlot.Id);

        Assert.Equal(TrainingRequestStatus.Planifiee, accepted.Status);
        var session = await _host.QueryAsync(db => db.Sessions.SingleAsync(s => s.TrainingRequestId == id));
        Assert.Equal(D12.AddHours(9), session.StartsAt);
    }

    [Fact]
    public async Task A_new_proposal_replaces_the_pending_one()
    {
        var a101 = await _host.RoomAsync("A101");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Excel avancé", D3.AddHours(14), 15, "LIG-L1-A");
        await ProposeAsync(id, D12.AddHours(9), a101.Id);
        var second = await ProposeAsync(id, D12.AddHours(14), a101.Id);
        Assert.Equal(TrainingRequestStatus.CreneauPropose, second.Status);
        var pending = second.Slots.Where(s => s.Origin == SlotOrigin.Administration && s.Status == SlotStatus.Propose).ToList();
        Assert.Single(pending);
        Assert.Equal(D12.AddHours(14), pending[0].StartsAt);
    }

    [Fact]
    public async Task A_request_with_a_pending_proposal_can_be_refused()
    {
        var a101 = await _host.RoomAsync("A101");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Excel avancé", D3.AddHours(14), 15, "LIG-L1-A");
        await ProposeAsync(id, D12.AddHours(9), a101.Id);
        var admin = await _host.AdminIdAsync();
        var refused = await _host.RunAsync<TrainingService, TrainingRequestDto>(s =>
            s.RefuseAsync(admin, id, new ReasonRequest { Reason = "Formation reportée au prochain semestre" }));
        Assert.Equal(TrainingRequestStatus.Refusee, refused.Status);
        Assert.DoesNotContain(refused.Slots, s => s.Status == SlotStatus.Propose);
    }

    [Fact]
    public async Task Accepting_an_alternative_slot_schedules_it_and_closes_the_others()
    {
        var docker = await _host.RequestByTitleAsync("Docker");
        var slot = docker.Slots.Single();
        var b202 = await _host.RoomAsync("B202");
        var accepted = await AcceptAsync(docker.Id, b202.Id, slot.Id);
        Assert.Equal(TrainingRequestStatus.Planifiee, accepted.Status);
        var session = await _host.QueryAsync(db => db.Sessions.SingleAsync(s => s.TrainingRequestId == docker.Id));
        Assert.Equal(slot.StartsAt, session.StartsAt);
        Assert.Equal(slot.EndsAt, session.EndsAt);
    }

    [Fact]
    public async Task Scheduling_notifies_the_teacher_and_the_concerned_students_only()
    {
        var a101 = await _host.RoomAsync("A101");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Initiation SAP", D12.AddHours(9), 15, "LIG-L1-A");
        await AcceptAsync(id, a101.Id);

        var sessionId = await _host.QueryAsync(db => db.Sessions.Where(s => s.TrainingRequestId == id).Select(s => s.Id).SingleAsync());
        var recipients = await _host.QueryAsync(db => db.Notifications
            .Where(n => (n.RelatedEntityType == "TrainingRequest" && n.RelatedEntityId == id)
                        || (n.RelatedEntityType == "TrainingSession" && n.RelatedEntityId == sessionId))
            .Select(n => new { n.User.Role, Cin = n.User.Student != null ? n.User.Student.Cin : null }).ToListAsync());
        Assert.Contains(recipients, r => r.Role == UserRole.Teacher);
        // RG5 : seuls les étudiants dont l'inscription est validée dans LIG-L1-A (Lina Mabrouk) sont notifiés.
        var students = recipients.Where(r => r.Role == UserRole.Student).ToList();
        Assert.NotEmpty(students);
        var ligStudents = await _host.QueryAsync(db => db.Applications
            .Where(a => a.Status == ApplicationStatus.Valide && a.Group!.Name == "LIG-L1-A")
            .Select(a => a.Student.Cin).ToListAsync());
        Assert.All(students, s => Assert.Contains(s.Cin, ligStudents));
        // Karim Jlassi (LIG L1, complément demandé, non validé) ne reçoit rien.
        Assert.DoesNotContain(students, s => s.Cin == "44444444");
    }

    [Fact]
    public async Task Student_calendar_is_computed_from_group_sessions_without_copies()
    {
        var sarra = await _host.UserIdByCinAsync("55555555");   // GLSI-L2-A
        var aymen = await _host.UserIdByCinAsync("88888888");   // RSS-L1-A
        var draft = await _host.UserIdByCinAsync("11111111");   // non inscrite
        var from = TestHost.Now.Date; var to = from.AddDays(30);

        var sarraEvents = await _host.RunAsync<CalendarService, List<CalendarEventDto>>(s => s.GetEventsAsync(sarra, UserRole.Student, from, to));
        var aymenEvents = await _host.RunAsync<CalendarService, List<CalendarEventDto>>(s => s.GetEventsAsync(aymen, UserRole.Student, from, to));
        var draftEvents = await _host.RunAsync<CalendarService, List<CalendarEventDto>>(s => s.GetEventsAsync(draft, UserRole.Student, from, to));

        Assert.Contains(sarraEvents, e => e.Title.Contains("Git"));
        Assert.DoesNotContain(sarraEvents, e => e.Title.Contains("cybersécurité"));
        Assert.Contains(aymenEvents, e => e.Title.Contains("cybersécurité"));
        Assert.Empty(draftEvents);

        // Une nouvelle séance planifiée apparaît immédiatement, sans aucune écriture par étudiant.
        var a101 = await _host.RoomAsync("A101");
        var id = await CreateRequestAsync("n.zouari@itbs.tn", "Soft skills", D12.AddHours(9), 20, "GLSI-L2-A");
        await AcceptAsync(id, a101.Id);
        sarraEvents = await _host.RunAsync<CalendarService, List<CalendarEventDto>>(s => s.GetEventsAsync(sarra, UserRole.Student, from, to));
        Assert.Contains(sarraEvents, e => e.Title == "Soft skills");
        Assert.Equal(1, await _host.QueryAsync(db => db.Sessions.CountAsync(s => s.TrainingRequestId == id)));
    }

    [Fact]
    public async Task Ics_export_contains_the_sessions_in_utc()
    {
        var sarra = await _host.UserIdByCinAsync("55555555");
        var bytes = await _host.RunAsync<CalendarService, byte[]>(s =>
            s.ExportIcsAsync(sarra, UserRole.Student, TestHost.Now.Date, TestHost.Now.Date.AddDays(30)));
        var ics = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.StartsWith("BEGIN:VCALENDAR", ics.TrimStart('﻿'));
        Assert.Contains("BEGIN:VEVENT", ics);
        // Atelier Git : 9h00 heure de Tunis = 08h00 UTC.
        Assert.Contains($"DTSTART:{D3:yyyyMMdd}T080000Z", ics);
        Assert.Contains("END:VCALENDAR", ics);
    }

    [Fact]
    public async Task Teacher_cannot_modify_a_request_of_another_teacher()
    {
        var docker = await _host.RequestByTitleAsync("Docker");          // Karim Ben Ali
        var other = await _host.UserIdAsync("n.zouari@itbs.tn");
        await Assert.ThrowsAsync<ForbiddenException>(() => _host.RunAsync<TrainingService, TrainingRequestDto>(s =>
            s.CancelAsync(other, docker.Id, new ReasonRequest { Reason = "Tentative d'annulation" })));
    }

    private static async Task<Exception?> Capture(Task task)
    {
        try { await task; return null; }
        catch (Exception ex) { return ex; }
    }
}
