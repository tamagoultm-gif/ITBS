using ITBS.Contracts;

namespace ITBS.Domain.Entities;

public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public NotificationKind Kind { get; set; }
    public string Category { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReadAtUtc { get; set; }
    public string? RelatedEntityType { get; set; }
    public int? RelatedEntityId { get; set; }
}

/// <summary>Journal des actions (BF-A7) : qui a fait quoi et quand. Ne contient jamais de secret.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public User? User { get; set; }
    public string Action { get; set; } = "";
    public string? EntityType { get; set; }
    public int? EntityId { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public class SystemSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>Compteur annuel pour la génération des matricules (ITBS-2026-00001).</summary>
public class RegistrationSequence
{
    public int Year { get; set; }
    /// <summary>Jeton de concurrence : deux validations simultanées ne peuvent pas obtenir le même numéro.</summary>
    public int LastValue { get; set; }
}
