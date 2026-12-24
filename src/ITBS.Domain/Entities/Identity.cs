using ITBS.Contracts;

namespace ITBS.Domain.Entities;

/// <summary>Compte de connexion (tous rôles confondus).</summary>
public class User
{
    public int Id { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Compte confirmé par code OTP (étudiants). Le personnel est créé vérifié.</summary>
    public bool IsVerified { get; set; }
    public OtpChannel PreferredOtpChannel { get; set; } = OtpChannel.Email;
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutUntilUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }
    /// <summary>Incrémenté à chaque changement de mot de passe : invalide les jetons existants.</summary>
    public int SecurityStamp { get; set; }

    public Student? Student { get; set; }
    public Teacher? Teacher { get; set; }
    public Administrator? Administrator { get; set; }
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    public bool IsStaff => Role is UserRole.Admin or UserRole.SuperAdmin;
}

public class OtpCode
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public OtpPurpose Purpose { get; set; }
    public OtpChannel Channel { get; set; }
    /// <summary>Le code n'est jamais stocké en clair (BCrypt).</summary>
    public string CodeHash { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime? ConsumedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public class Student
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string Cin { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public DateTime? BirthDate { get; set; }
    public string? BirthPlace { get; set; }
    public Gender? Gender { get; set; }
    public string? Nationality { get; set; }
    public string? ContactEmail { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Governorate { get; set; }
    public string? PostalCode { get; set; }
    public string? EmergencyContactName { get; set; }
    public string? EmergencyContactPhone { get; set; }
    /// <summary>Matricule attribué à la première validation (BF-A6).</summary>
    public string? RegistrationNumber { get; set; }
    public string? PhotoPath { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public ICollection<RegistrationApplication> Applications { get; set; } = new List<RegistrationApplication>();

    public string FullName => $"{FirstName} {LastName}".Trim();
}

public class Teacher
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string Matricule { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? Department { get; set; }
    public ICollection<TrainingRequest> TrainingRequests { get; set; } = new List<TrainingRequest>();
    public string FullName => $"{FirstName} {LastName}".Trim();
}

public class Administrator
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? Position { get; set; }
    public string FullName => $"{FirstName} {LastName}".Trim();
}
