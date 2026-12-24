namespace ITBS.Contracts;

public class LevelDto
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int Order { get; set; }
    public bool IsActive { get; set; } = true;
    public string Display => $"{Code} – {Name}";
}

public class LevelSaveRequest
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int Order { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ProgramDto
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Department { get; set; }
    public bool IsActive { get; set; } = true;
    public List<LevelDto> Levels { get; set; } = new();
    public string Display => $"{Code} – {Name}";
    public string LevelsDisplay => string.Join(", ", Levels.OrderBy(l => l.Order).Select(l => l.Code));
}

public class ProgramSaveRequest
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Department { get; set; }
    public bool IsActive { get; set; } = true;
    public List<int> LevelIds { get; set; } = new();
}

public class GroupDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int ProgramId { get; set; }
    public string ProgramCode { get; set; } = "";
    public int LevelId { get; set; }
    public string LevelCode { get; set; } = "";
    public string AcademicYear { get; set; } = "";
    public int Capacity { get; set; }
    public int StudentCount { get; set; }
    public bool IsActive { get; set; } = true;
    public string Display => $"{Name} ({ProgramCode} {LevelCode})";
}

public class GroupSaveRequest
{
    public string Name { get; set; } = "";
    public int ProgramId { get; set; }
    public int LevelId { get; set; }
    public string AcademicYear { get; set; } = "";
    public int Capacity { get; set; } = 30;
    public bool IsActive { get; set; } = true;
}

public class PeriodDto
{
    public int Id { get; set; }
    public string AcademicYear { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime OpensAt { get; set; }
    public DateTime ClosesAt { get; set; }
    public bool IsActive { get; set; }
    public bool IsOpen { get; set; }
    public int ApplicationCount { get; set; }
    public string Display => $"{Name} ({AcademicYear})";
}

public class PeriodSaveRequest
{
    public string AcademicYear { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime OpensAt { get; set; }
    public DateTime ClosesAt { get; set; }
    public bool IsActive { get; set; } = true;
}

public class DocumentTypeDto
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Extensions acceptées séparées par des virgules, ex. « pdf,jpg,png ».</summary>
    public string AcceptedFormats { get; set; } = "pdf,jpg,png";
    public int MaxSizeMb { get; set; } = 5;
    public bool IsActive { get; set; } = true;
}

public class DocumentTypeSaveRequest
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string AcceptedFormats { get; set; } = "pdf,jpg,png";
    public int MaxSizeMb { get; set; } = 5;
    public bool IsActive { get; set; } = true;
}

public class RequirementDto
{
    public int DocumentTypeId { get; set; }
    public string DocumentTypeCode { get; set; } = "";
    public string DocumentTypeName { get; set; } = "";
    public bool IsRequired { get; set; }
    public bool IsMandatory { get; set; }
    /// <summary>null : s'applique aux deux types d'inscription.</summary>
    public ApplicationType? AppliesTo { get; set; }
}

public class RequirementsSaveRequest
{
    public List<RequirementItem> Items { get; set; } = new();
}

public class RequirementItem
{
    public int DocumentTypeId { get; set; }
    public bool IsMandatory { get; set; } = true;
    public ApplicationType? AppliesTo { get; set; }
}

/// <summary>Paramètres système modifiables par le super-administrateur.</summary>
public class SystemSettingsDto
{
    public string InstitutionName { get; set; } = "ITBS – Institut de Formation";
    /// <summary>RG4 : délai minimum (heures) entre la demande et la formation.</summary>
    public int MinimumLeadHours { get; set; } = 48;
    public int MaxUploadSizeMb { get; set; } = 5;
    public int MinImageWidth { get; set; } = 800;
    public int MinImageHeight { get; set; } = 600;
    public double BlurThreshold { get; set; } = 60;
    public double DarknessThreshold { get; set; } = 55;
    public int SessionStartHour { get; set; } = 8;
    public int SessionEndHour { get; set; } = 19;
    public string RegistrationNumberPrefix { get; set; } = "ITBS";
}

/// <summary>Seuils de contrôle qualité des images (lisibles par tout utilisateur connecté).</summary>
public class ImageQualitySettingsDto
{
    public int MinImageWidth { get; set; } = 800;
    public int MinImageHeight { get; set; } = 600;
    /// <summary>Variance du laplacien en dessous de laquelle l'image est jugée floue.</summary>
    public double BlurThreshold { get; set; } = 60;
    /// <summary>Luminosité moyenne (0-255) en dessous de laquelle l'image est jugée trop sombre.</summary>
    public double DarknessThreshold { get; set; } = 55;
    public int MaxUploadSizeMb { get; set; } = 5;
}
