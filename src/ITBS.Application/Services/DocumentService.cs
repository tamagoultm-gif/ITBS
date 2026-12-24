using System.Security.Cryptography;
using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

public record DocumentContent(byte[] Content, string ContentType, string FileName);

/// <summary>Pièces justificatives : envoi, remplacement, consultation sécurisée et vérification (BF-E5, BF-E10, BF-A4).</summary>
public class DocumentService
{
    private readonly IAppDbContext _db;
    private readonly IFileStorage _storage;
    private readonly IClock _clock;
    private readonly AuditService _audit;
    private readonly NotificationService _notifications;
    private readonly SettingsService _settings;
    private readonly ApplicationService _applications;

    public DocumentService(IAppDbContext db, IFileStorage storage, IClock clock, AuditService audit,
        NotificationService notifications, SettingsService settings, ApplicationService applications)
    {
        _db = db; _storage = storage; _clock = clock; _audit = audit;
        _notifications = notifications; _settings = settings; _applications = applications;
    }

    public async Task<ApplicationDto> UploadAsync(int userId, int applicationId, int documentTypeId, string fileName,
        byte[] content, CancellationToken ct = default)
    {
        var app = await _applications.LoadOwnedAsync(userId, applicationId, ct, tracking: true);
        if (!ApplicationRules.StudentCanEdit(app.Status))
            throw new BusinessRuleException("DOSSIER_VERROUILLE", $"Le dossier est « {app.Status.ToLabel()} » : aucune pièce ne peut être ajoutée.");
        if (app.Program is null)
            throw new BusinessRuleException("FILIERE_REQUISE", "Choisissez d'abord votre filière : la liste des pièces en dépend.");

        var requirement = app.Program.Requirements.FirstOrDefault(r => r.DocumentTypeId == documentTypeId && r.AppliesToType(app.Type))
                          ?? throw new BusinessRuleException("PIECE_NON_EXIGEE", "Cette pièce n'est pas demandée pour votre filière.");
        var type = requirement.DocumentType;

        var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (ext == "jpeg") ext = "jpg";
        var accepted = type.AcceptedExtensions.Select(e => e == "jpeg" ? "jpg" : e).ToList();
        if (!accepted.Contains(ext))
            throw new BusinessRuleException("FORMAT_REFUSE", $"Format non accepté pour « {type.Name} ». Formats acceptés : {string.Join(", ", accepted).ToUpperInvariant()}.");

        var settings = await _settings.GetAsync(ct);
        var maxMb = Math.Min(type.MaxSizeMb, settings.MaxUploadSizeMb);
        if (content.Length == 0) throw new BusinessRuleException("FICHIER_VIDE", "Le fichier est vide.");
        if (content.Length > maxMb * 1024L * 1024L)
            throw new BusinessRuleException("FICHIER_TROP_LOURD", $"Le fichier dépasse la taille maximale autorisée ({maxMb} Mo).");

        var detected = FileSignatures.Detect(content);
        if (detected is null || detected != ext)
            throw new BusinessRuleException("FICHIER_INVALIDE", "Le contenu du fichier ne correspond pas à son extension (fichier corrompu ou renommé).");

        if (detected is "jpg" or "png" && FileSignatures.TryGetImageSize(content, out var width, out var height))
        {
            var minW = Math.Min(settings.MinImageWidth, settings.MinImageHeight);
            var minH = Math.Max(settings.MinImageWidth, settings.MinImageHeight);
            var shortSide = Math.Min(width, height);
            var longSide = Math.Max(width, height);
            if (shortSide < minW || longSide < minH)
                throw new BusinessRuleException("RESOLUTION_INSUFFISANTE",
                    $"Résolution insuffisante ({width}×{height}). Minimum requis : {settings.MinImageWidth}×{settings.MinImageHeight}. Reprenez le scan ou la photo.");
        }

        var existing = app.Documents.FirstOrDefault(d => d.DocumentTypeId == documentTypeId && d.IsCurrent);
        if (existing?.Status == DocumentStatus.Accepte)
            throw new BusinessRuleException("PIECE_DEJA_ACCEPTEE", $"La pièce « {type.Name} » a déjà été acceptée : elle ne peut plus être remplacée.");

        var key = await _storage.SaveAsync(content, ext, ct);
        var now = _clock.UtcNow;
        var safeName = Path.GetFileName(fileName);
        if (safeName.Length > 150) safeName = safeName[^150..];
        var doc = new ApplicationDocument
        {
            ApplicationId = app.Id,
            DocumentTypeId = documentTypeId,
            StorageKey = key,
            OriginalFileName = safeName,
            ContentType = FileSignatures.ContentTypeOf(ext),
            Format = ext,
            SizeBytes = content.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(content)),
            Status = DocumentStatus.Envoye,
            UploadedAtUtc = now,
            Version = (existing?.Version ?? 0) + 1,
            IsCurrent = true
        };
        if (existing is not null) existing.IsCurrent = false; // l'ancienne version reste dans l'historique
        app.Documents.Add(doc);
        app.UpdatedAtUtc = now;
        await _db.SaveChangesAsync(ct);
        _audit.Log(existing is null ? "Pièce envoyée" : "Pièce remplacée", "Application", app.Id,
            $"{type.Name} (v{doc.Version}, {doc.Format.ToUpperInvariant()}, {doc.SizeBytes / 1024} Ko)");
        await _db.SaveChangesAsync(ct);
        return await _applications.GetMineAsync(userId, app.Id, ct);
    }

    /// <summary>Supprime une pièce encore jamais examinée (brouillon uniquement).</summary>
    public async Task<ApplicationDto> DeleteAsync(int userId, int applicationId, int documentId, CancellationToken ct = default)
    {
        var app = await _applications.LoadOwnedAsync(userId, applicationId, ct, tracking: true);
        var doc = app.Documents.FirstOrDefault(d => d.Id == documentId && d.IsCurrent) ?? throw new NotFoundException("Pièce introuvable.");
        if (app.Status != ApplicationStatus.Brouillon || doc.Status != DocumentStatus.Envoye)
            throw new BusinessRuleException("SUPPRESSION_INTERDITE", "Seules les pièces d'un dossier en brouillon peuvent être supprimées. Utilisez « Remplacer ».");
        _db.Documents.Remove(doc);
        // Rétablit la version précédente éventuelle.
        var previous = app.Documents.Where(d => d.DocumentTypeId == doc.DocumentTypeId && d.Id != doc.Id).OrderByDescending(d => d.Version).FirstOrDefault();
        if (previous is not null) previous.IsCurrent = true;
        await _storage.DeleteAsync(doc.StorageKey, ct);
        _audit.Log("Pièce supprimée", "Application", app.Id, doc.OriginalFileName);
        await _db.SaveChangesAsync(ct);
        return await _applications.GetMineAsync(userId, app.Id, ct);
    }

    /// <summary>Contenu d'une pièce : uniquement pour l'étudiant concerné et l'administration.</summary>
    public async Task<DocumentContent> GetContentAsync(int userId, UserRole role, int documentId, CancellationToken ct = default)
    {
        var doc = await _db.Documents.AsNoTracking().Include(d => d.DocumentType)
                      .Include(d => d.Application).ThenInclude(a => a.Student)
                      .FirstOrDefaultAsync(d => d.Id == documentId, ct)
                  ?? throw new NotFoundException("Pièce introuvable.");
        var isAdmin = role is UserRole.Admin or UserRole.SuperAdmin;
        if (!isAdmin && doc.Application.Student.UserId != userId)
            throw new ForbiddenException("Vous n'êtes pas autorisé à consulter cette pièce.");
        var bytes = await _storage.ReadAsync(doc.StorageKey, ct);
        if (isAdmin)
        {
            _audit.Log("Pièce consultée", "Document", doc.Id, $"{doc.DocumentType.Name} (v{doc.Version})");
            await _db.SaveChangesAsync(ct);
        }
        return new DocumentContent(bytes, doc.ContentType, doc.OriginalFileName);
    }

    /// <summary>
    /// Vérification pièce par pièce. Un refus fait passer le dossier en « Complément demandé »
    /// (jamais directement en « Rejeté ») et l'étudiant est invité à remplacer la pièce.
    /// </summary>
    public async Task<ApplicationDocument> ReviewAsync(int adminUserId, int documentId, ReviewDocumentRequest request, CancellationToken ct = default)
    {
        var doc = await _db.Documents.Include(d => d.DocumentType)
                      .Include(d => d.Application).ThenInclude(a => a.Student).ThenInclude(s => s.User)
                      .Include(d => d.Application).ThenInclude(a => a.Program)
                      .FirstOrDefaultAsync(d => d.Id == documentId, ct)
                  ?? throw new NotFoundException("Pièce introuvable.");
        if (!doc.IsCurrent)
            throw new BusinessRuleException("VERSION_OBSOLETE", "Cette version de la pièce a été remplacée par l'étudiant.");
        var app = doc.Application;
        if (!ApplicationRules.AdminCanReview(app.Status))
            throw new BusinessRuleException("DOSSIER_NON_EXAMINABLE", $"Le dossier est « {app.Status.ToLabel()} » : les pièces ne peuvent plus être examinées.");

        var now = _clock.UtcNow;
        if (app.Status == ApplicationStatus.Soumis)
        {
            app.Status = ApplicationStatus.EnVerification;
            app.ReviewStartedAtUtc ??= now;
        }

        if (request.Accept)
        {
            doc.Status = DocumentStatus.Accepte;
            doc.RejectionReason = null;
            _audit.Log("Pièce acceptée", "Application", app.Id, doc.DocumentType.Name);
            _notifications.Notify(app.Student.User, "Pièce acceptée",
                $"Votre pièce « {doc.DocumentType.Name} » a été acceptée.", NotificationKind.Success, "Inscription", "Application", app.Id);
        }
        else
        {
            var reason = request.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(reason) || reason.Length < 5)
                throw new BusinessRuleException("MOTIF_OBLIGATOIRE", "Le motif du refus est obligatoire (5 caractères minimum).");
            doc.Status = DocumentStatus.Refuse;
            doc.RejectionReason = reason;
            _audit.Log("Pièce refusée", "Application", app.Id, $"{doc.DocumentType.Name} : {reason}");
            if (app.Status != ApplicationStatus.ComplementDemande)
            {
                ApplicationRules.EnsureTransition(app.Status, ApplicationStatus.ComplementDemande);
                app.Status = ApplicationStatus.ComplementDemande;
                _audit.Log("Dossier passé en « Complément demandé »", "Application", app.Id, "Suite au refus d'une pièce");
            }
            _notifications.Notify(app.Student.User, "Pièce refusée – complément demandé",
                $"Votre pièce « {doc.DocumentType.Name} » a été refusée.\nMotif : {reason}\nRemplacez-la depuis votre espace puis resoumettez votre dossier.",
                NotificationKind.Warning, "Inscription", "Application", app.Id);
        }
        doc.ReviewedAtUtc = now;
        doc.ReviewedByUserId = adminUserId;
        app.UpdatedAtUtc = now;
        await _db.SaveChangesAsync(ct);
        return doc;
    }
}

/// <summary>Détection du type réel d'un fichier par sa signature (« magic bytes »).</summary>
public static class FileSignatures
{
    public static string? Detect(byte[] c)
    {
        if (c.Length >= 5 && c[0] == 0x25 && c[1] == 0x50 && c[2] == 0x44 && c[3] == 0x46 && c[4] == 0x2D) return "pdf";
        if (c.Length >= 3 && c[0] == 0xFF && c[1] == 0xD8 && c[2] == 0xFF) return "jpg";
        if (c.Length >= 8 && c[0] == 0x89 && c[1] == 0x50 && c[2] == 0x4E && c[3] == 0x47 && c[4] == 0x0D && c[5] == 0x0A && c[6] == 0x1A && c[7] == 0x0A) return "png";
        return null;
    }

    public static string ContentTypeOf(string ext) => ext switch
    {
        "pdf" => "application/pdf",
        "jpg" or "jpeg" => "image/jpeg",
        "png" => "image/png",
        _ => "application/octet-stream"
    };

    /// <summary>Lit les dimensions d'une image PNG ou JPEG sans la décoder.</summary>
    public static bool TryGetImageSize(byte[] c, out int width, out int height)
    {
        width = height = 0;
        if (Detect(c) == "png" && c.Length >= 24)
        {
            width = (c[16] << 24) | (c[17] << 16) | (c[18] << 8) | c[19];
            height = (c[20] << 24) | (c[21] << 16) | (c[22] << 8) | c[23];
            return width > 0 && height > 0;
        }
        if (Detect(c) == "jpg")
        {
            var i = 2;
            while (i + 9 < c.Length)
            {
                if (c[i] != 0xFF) { i++; continue; }
                var marker = c[i + 1];
                if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { i += 2; continue; }
                var len = (c[i + 2] << 8) | c[i + 3];
                if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    height = (c[i + 5] << 8) | c[i + 6];
                    width = (c[i + 7] << 8) | c[i + 8];
                    return width > 0 && height > 0;
                }
                i += 2 + len;
            }
        }
        return false;
    }
}
