using ITBS.Application.Services;
using ITBS.Contracts;
using ITBS.Domain.Rules;
using ITBS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ITBS.UnitTests;

/// <summary>Circuit complet du dossier d'inscription sur une vraie base (§5.3 du cahier des charges).</summary>
public class RegistrationWorkflowTests : IAsyncLifetime
{
    private TestHost _host = null!;
    public async Task InitializeAsync() => _host = await TestHost.CreateAsync();
    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Application_cannot_be_validated_while_documents_are_pending()
    {
        var app = await _host.ApplicationOfAsync("33333333");
        Assert.Equal(ApplicationStatus.EnVerification, app.Status);
        var admin = await _host.AdminIdAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AdminApplicationService, ApplicationDto>(s =>
            s.DecideAsync(admin, app.Id, new DecisionRequest { Action = DecisionAction.Validation })));
        Assert.Equal("PIECES_NON_ACCEPTEES", ex.Code);

        var after = await _host.ApplicationOfAsync("33333333");
        Assert.Equal(ApplicationStatus.EnVerification, after.Status);
        Assert.Null(after.RegistrationNumber);
    }

    [Fact]
    public async Task Refusing_a_document_requests_a_complement_instead_of_rejecting()
    {
        var app = await _host.ApplicationOfAsync("33333333");
        var doc = app.Documents.First(d => d.Status == DocumentStatus.Envoye);
        var admin = await _host.AdminIdAsync();

        await _host.RunAsync<DocumentService>(s => s.ReviewAsync(admin, doc.Id,
            new ReviewDocumentRequest { Accept = false, Reason = "Scan illisible, merci de renvoyer." }));

        var after = await _host.ApplicationOfAsync("33333333");
        Assert.Equal(ApplicationStatus.ComplementDemande, after.Status);
        var refused = after.Documents.Single(d => d.Id == doc.Id);
        Assert.Equal(DocumentStatus.Refuse, refused.Status);
        Assert.Equal("Scan illisible, merci de renvoyer.", refused.RejectionReason);

        var studentId = await _host.UserIdByCinAsync("33333333");
        var notification = await _host.QueryAsync(db => db.Notifications.Where(n => n.UserId == studentId)
            .OrderByDescending(n => n.Id).FirstAsync());
        Assert.Contains("refusée", notification.Title);
        Assert.Contains(_host.Emails.Sent, e => e.Subject.Contains("refusée"));
    }

    [Fact]
    public async Task Refusal_without_reason_is_rejected_server_side()
    {
        var app = await _host.ApplicationOfAsync("33333333");
        var doc = app.Documents.First(d => d.Status == DocumentStatus.Envoye);
        var admin = await _host.AdminIdAsync();
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<DocumentService>(s =>
            s.ReviewAsync(admin, doc.Id, new ReviewDocumentRequest { Accept = false, Reason = " " })));
        Assert.Equal("MOTIF_OBLIGATOIRE", ex.Code);
    }

    [Fact]
    public async Task Full_cycle_replace_resubmit_accept_and_validate()
    {
        const string cin = "44444444";
        var studentId = await _host.UserIdByCinAsync(cin);
        var admin = await _host.AdminIdAsync();
        var app = await _host.ApplicationOfAsync(cin);
        Assert.Equal(ApplicationStatus.ComplementDemande, app.Status);
        var refused = app.Documents.Single(d => d.IsCurrent && d.Status == DocumentStatus.Refuse);

        // L'étudiant ne peut pas resoumettre sans remplacer la pièce refusée.
        var blocked = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<ApplicationService, ApplicationDto>(s =>
            s.SubmitAsync(studentId, app.Id, new SubmitApplicationRequest { DeclarationAccepted = true })));
        Assert.Equal("PIECES_MANQUANTES", blocked.Code);

        // Remplacement : nouvelle version, l'ancienne est conservée mais n'est plus courante.
        var pdf = SeedData.SpecimenPdf(refused.DocumentType.Name, "Karim JLASSI", cin);
        await _host.RunAsync<DocumentService, ApplicationDto>(s => s.UploadAsync(studentId, app.Id, refused.DocumentTypeId, "releve.pdf", pdf));
        var replaced = await _host.ApplicationOfAsync(cin);
        var versions = replaced.Documents.Where(d => d.DocumentTypeId == refused.DocumentTypeId).OrderBy(d => d.Version).ToList();
        Assert.Equal(2, versions.Count);
        Assert.False(versions[0].IsCurrent);
        Assert.True(versions[1].IsCurrent);
        Assert.Equal(DocumentStatus.Envoye, versions[1].Status);

        var submitted = await _host.RunAsync<ApplicationService, ApplicationDto>(s =>
            s.SubmitAsync(studentId, app.Id, new SubmitApplicationRequest { DeclarationAccepted = true }));
        Assert.Equal(ApplicationStatus.Soumis, submitted.Status);

        // L'ancienne version ne peut plus être examinée.
        var obsolete = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<DocumentService>(s =>
            s.ReviewAsync(admin, versions[0].Id, new ReviewDocumentRequest { Accept = true })));
        Assert.Equal("VERSION_OBSOLETE", obsolete.Code);

        await _host.RunAsync<DocumentService>(s => s.ReviewAsync(admin, versions[1].Id, new ReviewDocumentRequest { Accept = true }));
        var decided = await _host.RunAsync<AdminApplicationService, ApplicationDto>(s =>
            s.DecideAsync(admin, app.Id, new DecisionRequest { Action = DecisionAction.Validation }));

        Assert.Equal(ApplicationStatus.Valide, decided.Status);
        Assert.Matches(@"^ITBS-2026-\d{5}$", decided.RegistrationNumber!);
        Assert.Equal("LIG-L1-A", decided.GroupName);
        Assert.True(decided.CanDownloadCertificate);

        var lastSeq = await _host.QueryAsync(db => db.RegistrationSequences.SingleAsync(s => s.Year == 2026));
        Assert.Equal($"ITBS-2026-{lastSeq.LastValue:D5}", decided.RegistrationNumber);

        var cert = await _host.RunAsync<AdminApplicationService, DocumentContent>(s => s.GetCertificateAsync(studentId, UserRole.Student, app.Id));
        Assert.Equal("application/pdf", cert.ContentType);
        Assert.True(cert.Content.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(cert.Content, 0, 4));
    }

    [Fact]
    public async Task Rejection_requires_a_meaningful_comment()
    {
        var app = await _host.ApplicationOfAsync("22222222");
        var admin = await _host.AdminIdAsync();
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AdminApplicationService, ApplicationDto>(s =>
            s.DecideAsync(admin, app.Id, new DecisionRequest { Action = DecisionAction.Rejet, Comment = "non" })));
        Assert.Equal("COMMENTAIRE_OBLIGATOIRE", ex.Code);

        var ok = await _host.RunAsync<AdminApplicationService, ApplicationDto>(s =>
            s.DecideAsync(admin, app.Id, new DecisionRequest { Action = DecisionAction.Rejet, Comment = "Dossier hors délai et incomplet." }));
        Assert.Equal(ApplicationStatus.Rejete, ok.Status);
    }

    [Fact]
    public async Task Incomplete_draft_cannot_be_submitted()
    {
        var studentId = await _host.UserIdByCinAsync("11111111");
        var app = await _host.ApplicationOfAsync("11111111");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<ApplicationService, ApplicationDto>(s =>
            s.SubmitAsync(studentId, app.Id, new SubmitApplicationRequest { DeclarationAccepted = true })));
        Assert.Contains(ex.Code, new[] { "FORMULAIRE_INCOMPLET", "PIECES_MANQUANTES" });
    }

    [Fact]
    public async Task Students_cannot_read_documents_of_other_students()
    {
        var other = await _host.ApplicationOfAsync("33333333");
        var docId = other.Documents.First().Id;
        var intruder = await _host.UserIdByCinAsync("11111111");

        await Assert.ThrowsAsync<ForbiddenException>(() => _host.RunAsync<DocumentService, DocumentContent>(s =>
            s.GetContentAsync(intruder, UserRole.Student, docId)));

        var owner = await _host.UserIdByCinAsync("33333333");
        var own = await _host.RunAsync<DocumentService, DocumentContent>(s => s.GetContentAsync(owner, UserRole.Student, docId));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(own.Content, 0, 4));

        // La consultation par l'administration est tracée.
        var admin = await _host.AdminIdAsync();
        _host.CurrentUser.UserId = admin; _host.CurrentUser.Role = UserRole.Admin;
        await _host.RunAsync<DocumentService, DocumentContent>(s => s.GetContentAsync(admin, UserRole.Admin, docId));
        Assert.True(await _host.QueryAsync(db => db.AuditLogs.AnyAsync(l => l.Action == "Pièce consultée" && l.EntityId == docId && l.UserId == admin)));
    }

    [Fact]
    public async Task Students_cannot_open_applications_of_other_students()
    {
        var other = await _host.ApplicationOfAsync("33333333");
        var intruder = await _host.UserIdByCinAsync("11111111");
        await Assert.ThrowsAnyAsync<Exception>(() => _host.RunAsync<ApplicationService, ApplicationDto>(s => s.GetMineAsync(intruder, other.Id)));
    }

    [Fact]
    public async Task Renamed_file_is_rejected_by_signature_check()
    {
        var studentId = await _host.UserIdByCinAsync("11111111");
        var app = await _host.ApplicationOfAsync("11111111");
        var typeId = await _host.QueryAsync(db => db.Requirements.Where(r => r.ProgramId == app.ProgramId && r.IsMandatory)
            .Select(r => r.DocumentTypeId).FirstAsync());
        var fake = System.Text.Encoding.UTF8.GetBytes("MZ – ceci n'est pas un PDF");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<DocumentService, ApplicationDto>(s =>
            s.UploadAsync(studentId, app.Id, typeId, "piece.pdf", fake)));
        Assert.Equal("FICHIER_INVALIDE", ex.Code);
    }
}
