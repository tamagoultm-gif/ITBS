using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Infrastructure.Pdf;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace ITBS.Infrastructure.Data;

/// <summary>
/// Données de démonstration (fictives) : comptes de chaque rôle, filières, groupes, salles,
/// dossiers dans tous les états, demandes de formation et séances. Aucune donnée réelle.
/// </summary>
public static class SeedData
{
    public const string SuperAdminPassword = "SuperAdmin@2026";
    public const string AdminPassword = "Admin@2026";
    public const string TeacherPassword = "Enseignant@2026";
    public const string StudentPassword = "Etudiant@2026";

    public static async Task SeedReferenceAsync(AppDbContext db, IPasswordHasher hasher, IClock clock)
    {
        var now = clock.UtcNow;
        db.Settings.AddRange(
            new SystemSetting { Key = nameof(SystemSettingsDto.InstitutionName), Value = "ITBS – Institut de Formation", UpdatedAtUtc = now },
            new SystemSetting { Key = nameof(SystemSettingsDto.MinimumLeadHours), Value = "48", UpdatedAtUtc = now },
            new SystemSetting { Key = nameof(SystemSettingsDto.MaxUploadSizeMb), Value = "5", UpdatedAtUtc = now });

        // Super-administrateur initial (obligatoire même sans données de démonstration).
        db.Users.Add(new User
        {
            Email = "superadmin@itbs.tn", PasswordHash = hasher.Hash(SuperAdminPassword), Role = UserRole.SuperAdmin,
            IsActive = true, IsVerified = true, CreatedAtUtc = now,
            Administrator = new Administrator { FirstName = "Hela", LastName = "Super-Admin", Position = "Direction des systèmes d'information" }
        });
        await db.SaveChangesAsync();
    }

    public static async Task SeedDemoAsync(AppDbContext db, IPasswordHasher hasher, IFileStorage storage, IClock clock)
    {
        var now = clock.UtcNow;
        var today = clock.LocalNow.Date;

        // ------------------------------------------------------------ Niveaux & filières
        var levels = new[]
        {
            new AcademicLevel { Code = "L1", Name = "1re année Licence", Order = 1 },
            new AcademicLevel { Code = "L2", Name = "2e année Licence", Order = 2 },
            new AcademicLevel { Code = "L3", Name = "3e année Licence", Order = 3 },
            new AcademicLevel { Code = "M1", Name = "1re année Mastère", Order = 4 },
            new AcademicLevel { Code = "M2", Name = "2e année Mastère", Order = 5 }
        };
        db.Levels.AddRange(levels);
        AcademicLevel L(string code) => levels.First(l => l.Code == code);

        AcademicProgram Program(string code, string name, string dept, string desc, params string[] lv)
        {
            var p = new AcademicProgram { Code = code, Name = name, Department = dept, Description = desc };
            foreach (var c in lv) p.Levels.Add(new ProgramLevel { Level = L(c) });
            db.Programs.Add(p);
            return p;
        }
        var glsi = Program("GLSI", "Génie Logiciel et Systèmes d'Information", "Informatique", "Conception et développement d'applications, bases de données, méthodes agiles.", "L1", "L2", "L3");
        var rss = Program("RSS", "Réseaux, Systèmes et Sécurité", "Informatique", "Administration des réseaux, systèmes, cybersécurité et cloud.", "L1", "L2", "L3");
        var lig = Program("LIG", "Licence en Informatique de Gestion", "Gestion", "Informatique appliquée à la gestion des entreprises.", "L1", "L2", "L3");
        var mds = Program("MDS", "Mastère Data Science et IA", "Informatique", "Science des données, apprentissage automatique, big data.", "M1", "M2");
        var gme = Program("GME", "Gestion et Management des Entreprises", "Gestion", "Management, comptabilité, marketing et finance.", "L1", "L2", "L3");
        var programs = new[] { glsi, rss, lig, mds, gme };

        // ------------------------------------------------------------ Pièces justificatives
        DocumentType Doc(string code, string name, string desc, string formats = "pdf,jpg,png", int max = 5)
        {
            var d = new DocumentType { Code = code, Name = name, Description = desc, AcceptedFormats = formats, MaxSizeMb = max };
            db.DocumentTypes.Add(d);
            return d;
        }
        var cin = Doc("CIN", "Copie de la CIN", "Recto et verso de la carte d'identité nationale, lisibles.");
        var photo = Doc("PHOTO", "Photo d'identité", "Photo récente, fond clair, format portrait.", "jpg,png", 2);
        var releveBac = Doc("RELEVE_BAC", "Relevé de notes du baccalauréat", "Relevé officiel de la session de réussite.");
        var diplomeBac = Doc("DIPLOME_BAC", "Diplôme du baccalauréat", "Diplôme ou attestation de réussite au baccalauréat.");
        var naissance = Doc("EXTRAIT_NAISSANCE", "Extrait de naissance", "Extrait de naissance datant de moins de 3 mois.");
        var relevesSup = Doc("RELEVES_SUP", "Relevés de notes universitaires", "Relevés de toutes les années d'études supérieures.", "pdf", 8);
        var licence = Doc("DIPLOME_LICENCE", "Diplôme de licence", "Diplôme de licence ou attestation de réussite (mastère).");
        var reussite = Doc("ATTESTATION_REUSSITE", "Attestation de réussite de l'année précédente", "Pour la réinscription uniquement.");
        Doc("CERTIFICAT_MEDICAL", "Certificat médical", "Certificat d'aptitude (facultatif).");

        void Require(AcademicProgram p, DocumentType d, bool mandatory = true, ApplicationType? appliesTo = null)
            => p.Requirements.Add(new ProgramDocumentRequirement { DocumentType = d, IsMandatory = mandatory, AppliesTo = appliesTo });
        foreach (var p in new[] { glsi, rss, lig, gme })
        {
            Require(p, cin); Require(p, photo);
            Require(p, releveBac, true, ApplicationType.NouvelleInscription);
            Require(p, diplomeBac, true, ApplicationType.NouvelleInscription);
            Require(p, naissance, true, ApplicationType.NouvelleInscription);
            Require(p, reussite, true, ApplicationType.Reinscription);
        }
        Require(mds, cin); Require(mds, photo); Require(mds, diplomeBac); Require(mds, relevesSup); Require(mds, licence);
        Require(mds, reussite, true, ApplicationType.Reinscription);

        // ------------------------------------------------------------ Périodes & groupes
        var previousPeriod = new RegistrationPeriod
        {
            AcademicYear = "2025-2026", Name = "Inscriptions 2025-2026",
            OpensAt = today.AddYears(-1).AddDays(-30), ClosesAt = today.AddYears(-1).AddDays(30).AddHours(23).AddMinutes(59), IsActive = true
        };
        var period = new RegistrationPeriod
        {
            AcademicYear = "2026-2027", Name = "Inscriptions 2026-2027",
            OpensAt = today.AddDays(-30), ClosesAt = today.AddDays(60).AddHours(23).AddMinutes(59), IsActive = true
        };
        db.Periods.AddRange(previousPeriod, period);

        AcademicGroup Group(AcademicProgram p, string level, string suffix, int capacity = 30)
        {
            var g = new AcademicGroup { Name = $"{p.Code}-{level}-{suffix}", Program = p, Level = L(level), AcademicYear = "2026-2027", Capacity = capacity };
            db.Groups.Add(g);
            return g;
        }
        var glsiL1A = Group(glsi, "L1", "A"); Group(glsi, "L1", "B");
        var glsiL2A = Group(glsi, "L2", "A", 28); var glsiL3A = Group(glsi, "L3", "A", 25);
        var rssL1A = Group(rss, "L1", "A"); var rssL2A = Group(rss, "L2", "A", 24); Group(rss, "L3", "A", 22);
        var ligL1A = Group(lig, "L1", "A"); Group(lig, "L2", "A");
        var mdsM1A = Group(mds, "M1", "A", 20); Group(mds, "M2", "A", 20);
        Group(gme, "L1", "A", 35);

        // ------------------------------------------------------------ Personnel
        var admin = new User
        {
            Email = "admin@itbs.tn", PasswordHash = hasher.Hash(AdminPassword), Role = UserRole.Admin, IsActive = true, IsVerified = true,
            CreatedAtUtc = now.AddDays(-60), Phone = "+21671000001",
            Administrator = new Administrator { FirstName = "Rim", LastName = "Hammami", Position = "Responsable de la scolarité" }
        };
        var admin2 = new User
        {
            Email = "scolarite@itbs.tn", PasswordHash = hasher.Hash(AdminPassword), Role = UserRole.Admin, IsActive = true, IsVerified = true,
            CreatedAtUtc = now.AddDays(-50),
            Administrator = new Administrator { FirstName = "Walid", LastName = "Saidi", Position = "Agent de scolarité" }
        };
        db.Users.AddRange(admin, admin2);

        Teacher NewTeacher(string email, string first, string last, string dept, string matricule)
        {
            var u = new User
            {
                Email = email, PasswordHash = hasher.Hash(TeacherPassword), Role = UserRole.Teacher, IsActive = true, IsVerified = true,
                CreatedAtUtc = now.AddDays(-45),
                Teacher = new Teacher { FirstName = first, LastName = last, Department = dept, Matricule = matricule }
            };
            db.Users.Add(u);
            return u.Teacher!;
        }
        var tBenAli = NewTeacher("enseignant@itbs.tn", "Karim", "Ben Ali", "Génie logiciel", "ENS-0001");
        var tTrabelsi = NewTeacher("s.trabelsi@itbs.tn", "Salma", "Trabelsi", "Réseaux et sécurité", "ENS-0002");
        var tGharbi = NewTeacher("m.gharbi@itbs.tn", "Mourad", "Gharbi", "Data science", "ENS-0003");
        NewTeacher("n.zouari@itbs.tn", "Nadia", "Zouari", "Gestion", "ENS-0004");

        // ------------------------------------------------------------ Salles
        Classroom Room(string name, string building, int capacity, ClassroomType type, bool projector, bool computers, int pcs, bool internet, string? other = null)
        {
            var c = new Classroom
            {
                Name = name, Building = building, Capacity = capacity, Type = type, HasProjector = projector,
                HasComputers = computers, ComputerCount = pcs, HasInternet = internet, OtherEquipment = other
            };
            db.Classrooms.Add(c);
            return c;
        }
        var a101 = Room("A101", "A", 40, ClassroomType.Cours, true, false, 0, true);
        var a102 = Room("A102", "A", 30, ClassroomType.Cours, true, false, 0, false);
        Room("A103", "A", 25, ClassroomType.Cours, false, false, 0, false, "Tableau blanc");
        var b201 = Room("B201 – Labo Info 1", "B", 24, ClassroomType.Laboratoire, true, true, 24, true);
        Room("B202 – Labo Info 2", "B", 28, ClassroomType.Laboratoire, true, true, 28, true);
        var b203 = Room("B203 – Labo Réseaux", "B", 20, ClassroomType.Laboratoire, true, true, 20, true, "Baies réseau, routeurs et commutateurs");
        var amphi = Room("Amphi Ibn Khaldoun", "C", 200, ClassroomType.Amphitheatre, true, false, 0, true, "Sonorisation, micro sans fil");
        a102.UnavailablePeriods.Add(new ClassroomUnavailablePeriod
        {
            StartsAt = NextWorkday(today.AddDays(6)).AddHours(8), EndsAt = NextWorkday(today.AddDays(6)).AddHours(18),
            Reason = "Maintenance du vidéoprojecteur"
        });
        var examDay = NextWorkday(today.AddDays(5));
        b203.UnavailablePeriods.Add(new ClassroomUnavailablePeriod
        {
            StartsAt = examDay.AddHours(13), EndsAt = examDay.AddHours(18), Reason = "Examen de travaux pratiques"
        });

        await db.SaveChangesAsync();

        // ------------------------------------------------------------ Étudiants & dossiers
        var students = new List<(Student Student, User User)>();
        (Student, User) NewStudent(string cinNumber, string first, string last, string email, Gender gender, DateTime birth, string city, string phone)
        {
            var u = new User
            {
                Email = email, Phone = phone, PasswordHash = hasher.Hash(StudentPassword), Role = UserRole.Student, IsActive = true, IsVerified = true,
                CreatedAtUtc = now.AddDays(-20),
                Student = new Student
                {
                    Cin = cinNumber, FirstName = first, LastName = last.ToUpperInvariant(), ContactEmail = email, Phone = phone, Gender = gender,
                    BirthDate = birth, BirthPlace = city, Nationality = "Tunisienne", Address = $"{(int)(birth.Day * 7)} rue de la République",
                    City = city, Governorate = city, PostalCode = "1000", EmergencyContactName = "Parent " + last, EmergencyContactPhone = "+21698000000",
                    CreatedAtUtc = now.AddDays(-20), UpdatedAtUtc = now.AddDays(-2)
                }
            };
            db.Users.Add(u);
            students.Add((u.Student!, u));
            return (u.Student!, u);
        }

        RegistrationApplication NewApp((Student s, User u) st, AcademicProgram p, string level, ApplicationType type, ApplicationStatus status, int submittedDaysAgo)
        {
            var app = new RegistrationApplication
            {
                Student = st.s, Period = period, Program = p, Level = L(level), Type = type, Status = status,
                BacSection = p == gme || p == lig ? "Économie et Gestion" : "Mathématiques", BacYear = 2024, BacAverage = 13.45m,
                BacMention = "Assez bien", BacInstitution = "Lycée pilote de " + st.s.City, CurrentStep = 6,
                DeclarationAccepted = status != ApplicationStatus.Brouillon,
                CreatedAtUtc = now.AddDays(-submittedDaysAgo - 2), UpdatedAtUtc = now.AddDays(-Math.Max(0, submittedDaysAgo - 1))
            };
            if (status != ApplicationStatus.Brouillon)
            {
                app.SubmittedAtUtc = now.AddDays(-submittedDaysAgo);
                app.FirstSubmittedAtUtc = app.SubmittedAtUtc;
            }
            db.Applications.Add(app);
            return app;
        }

        async Task AddDocsAsync(RegistrationApplication app, DocumentStatus status, string? refusedCode = null, string? refusedReason = null)
        {
            foreach (var req in app.Program!.Requirements.Where(r => r.AppliesToType(app.Type) && r.IsMandatory))
            {
                var isRefused = req.DocumentType.Code == refusedCode;
                // Format cohérent avec les formats acceptés par le type de pièce (ex. photo : jpg/png uniquement).
                var asImage = !req.DocumentType.AcceptedFormats.Split(',').Contains("pdf");
                var pdf = asImage
                    ? SpecimenPng(600, 800)
                    : SpecimenPdf(req.DocumentType.Name, $"{app.Student.FirstName} {app.Student.LastName}", app.Student.Cin);
                var format = asImage ? "png" : "pdf";
                var key = await storage.SaveAsync(pdf, format);
                app.Documents.Add(new ApplicationDocument
                {
                    DocumentType = req.DocumentType, StorageKey = key, OriginalFileName = $"{req.DocumentType.Code.ToLowerInvariant()}.{format}",
                    ContentType = asImage ? "image/png" : "application/pdf", Format = format, SizeBytes = pdf.Length,
                    Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdf)),
                    Status = isRefused ? DocumentStatus.Refuse : status, RejectionReason = isRefused ? refusedReason : null,
                    UploadedAtUtc = app.SubmittedAtUtc ?? now, ReviewedAtUtc = status == DocumentStatus.Envoye && !isRefused ? null : now.AddDays(-1),
                    ReviewedByUserId = status == DocumentStatus.Envoye && !isRefused ? null : admin.Id, Version = 1, IsCurrent = true
                });
            }
        }

        var seq = 0;
        void Validate(RegistrationApplication app, AcademicGroup group, int decidedDaysAgo)
        {
            seq++;
            app.Status = ApplicationStatus.Valide;
            app.Group = group;
            app.RegistrationNumber = $"ITBS-{clock.LocalNow.Year}-{seq:D5}";
            app.Student.RegistrationNumber = app.RegistrationNumber;
            app.CertificateCode = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(10));
            app.ReviewStartedAtUtc = now.AddDays(-decidedDaysAgo - 1);
            app.DecisionAtUtc = now.AddDays(-decidedDaysAgo);
            app.Decisions.Add(new ApplicationDecision { AdminUserId = admin.Id, Action = DecisionAction.Validation, Comment = "Dossier complet et conforme.", CreatedAtUtc = app.DecisionAtUtc.Value });
        }

        // 1. Brouillon (compte de démonstration étudiant principal)
        var yasmine = NewStudent("11111111", "Yasmine", "Ben Salah", "etudiant@itbs.tn", Gender.Feminin, new DateTime(2006, 3, 14), "Tunis", "+21622111111");
        var draft = NewApp(yasmine, glsi, "L1", ApplicationType.NouvelleInscription, ApplicationStatus.Brouillon, 0);
        draft.CurrentStep = 3; draft.BacAverage = null; draft.BacYear = null;

        // 2. Soumis
        var omar = NewStudent("22222222", "Omar", "Haddad", "omar.haddad@demo.itbs.tn", Gender.Masculin, new DateTime(2006, 7, 2), "Sfax", "+21622222222");
        var submitted = NewApp(omar, rss, "L1", ApplicationType.NouvelleInscription, ApplicationStatus.Soumis, 1);

        // 3. En vérification
        var ines = NewStudent("33333333", "Ines", "Mansouri", "ines.mansouri@demo.itbs.tn", Gender.Feminin, new DateTime(2005, 11, 20), "Sousse", "+21622333333");
        var review = NewApp(ines, glsi, "L1", ApplicationType.NouvelleInscription, ApplicationStatus.EnVerification, 3);
        review.ReviewStartedAtUtc = now.AddDays(-1);

        // 4. Complément demandé (pièce refusée)
        var karim = NewStudent("44444444", "Karim", "Jlassi", "karim.jlassi@demo.itbs.tn", Gender.Masculin, new DateTime(2006, 1, 9), "Nabeul", "+21622444444");
        var complement = NewApp(karim, lig, "L1", ApplicationType.NouvelleInscription, ApplicationStatus.ComplementDemande, 5);
        complement.ReviewStartedAtUtc = now.AddDays(-2);

        // 5-6. Validés (réinscription en L2 GLSI)
        var sarra = NewStudent("55555555", "Sarra", "Ayari", "sarra.ayari@demo.itbs.tn", Gender.Feminin, new DateTime(2005, 5, 30), "Tunis", "+21622555555");
        var sarraApp = NewApp(sarra, glsi, "L2", ApplicationType.Reinscription, ApplicationStatus.EnVerification, 10);
        var mehdi = NewStudent("66666666", "Mehdi", "Bouaziz", "mehdi.bouaziz@demo.itbs.tn", Gender.Masculin, new DateTime(2005, 9, 12), "Bizerte", "+21622666666");
        var mehdiApp = NewApp(mehdi, glsi, "L2", ApplicationType.Reinscription, ApplicationStatus.EnVerification, 9);

        // 7. Rejeté
        var nour = NewStudent("77777777", "Nour", "Chaabane", "nour.chaabane@demo.itbs.tn", Gender.Feminin, new DateTime(2006, 4, 4), "Monastir", "+21622777777");
        var rejected = NewApp(nour, mds, "M1", ApplicationType.NouvelleInscription, ApplicationStatus.Rejete, 8);

        // 8. Validé RSS L1
        var aymen = NewStudent("88888888", "Aymen", "Kefi", "aymen.kefi@demo.itbs.tn", Gender.Masculin, new DateTime(2006, 8, 17), "Kairouan", "+21622888888");
        var aymenApp = NewApp(aymen, rss, "L1", ApplicationType.NouvelleInscription, ApplicationStatus.EnVerification, 7);

        // Étudiants supplémentaires validés pour remplir les groupes
        var extra = new (string First, string Last, Gender G, AcademicProgram P, string Lv, AcademicGroup Grp)[]
        {
            ("Amine", "Gharsalli", Gender.Masculin, glsi, "L2", glsiL2A), ("Rania", "Dridi", Gender.Feminin, glsi, "L2", glsiL2A),
            ("Hamza", "Mejri", Gender.Masculin, glsi, "L2", glsiL2A), ("Fatma", "Khelifi", Gender.Feminin, glsi, "L3", glsiL3A),
            ("Youssef", "Sassi", Gender.Masculin, glsi, "L3", glsiL3A), ("Mariem", "Toumi", Gender.Feminin, rss, "L1", rssL1A),
            ("Bilel", "Hamdi", Gender.Masculin, rss, "L2", rssL2A), ("Eya", "Brahmi", Gender.Feminin, mds, "M1", mdsM1A),
            ("Skander", "Feki", Gender.Masculin, glsi, "L1", glsiL1A), ("Lina", "Mabrouk", Gender.Feminin, lig, "L1", ligL1A)
        };
        var extraApps = new List<(RegistrationApplication App, AcademicGroup Group)>();
        for (var i = 0; i < extra.Length; i++)
        {
            var e = extra[i];
            var st = NewStudent($"0{9100000 + i * 137:D7}", e.First, e.Last, $"{e.First.ToLowerInvariant()}.{e.Last.ToLowerInvariant()}@demo.itbs.tn",
                e.G, new DateTime(2004 + i % 3, 1 + i % 12, 3 + i), "Tunis", $"+2162390{i:D4}");
            var app = NewApp(st, e.P, e.Lv, e.Lv == "L1" || e.Lv == "M1" ? ApplicationType.NouvelleInscription : ApplicationType.Reinscription,
                ApplicationStatus.EnVerification, 12 + i);
            extraApps.Add((app, e.Grp));
        }

        await db.SaveChangesAsync();

        await AddDocsAsync(submitted, DocumentStatus.Envoye);
        await AddDocsAsync(review, DocumentStatus.Envoye);
        var firstReviewDoc = review.Documents.First(); firstReviewDoc.Status = DocumentStatus.Accepte; firstReviewDoc.ReviewedAtUtc = now.AddHours(-20); firstReviewDoc.ReviewedByUserId = admin.Id;
        await AddDocsAsync(complement, DocumentStatus.Accepte, "RELEVE_BAC", "Le relevé est illisible (photo floue) : merci de le scanner à nouveau.");
        await AddDocsAsync(sarraApp, DocumentStatus.Accepte);
        await AddDocsAsync(mehdiApp, DocumentStatus.Accepte);
        await AddDocsAsync(aymenApp, DocumentStatus.Accepte);
        await AddDocsAsync(rejected, DocumentStatus.Accepte);
        foreach (var (app, _) in extraApps) await AddDocsAsync(app, DocumentStatus.Accepte);

        Validate(sarraApp, glsiL2A, 6);
        Validate(mehdiApp, glsiL2A, 5);
        Validate(aymenApp, rssL1A, 4);
        foreach (var (app, group) in extraApps) Validate(app, group, 3);
        db.RegistrationSequences.Add(new RegistrationSequence { Year = clock.LocalNow.Year, LastValue = seq });

        rejected.DecisionAtUtc = now.AddDays(-4);
        rejected.ReviewStartedAtUtc = now.AddDays(-6);
        rejected.Decisions.Add(new ApplicationDecision
        {
            AdminUserId = admin.Id, Action = DecisionAction.Rejet, CreatedAtUtc = rejected.DecisionAtUtc.Value,
            Comment = "Le diplôme de licence requis pour l'accès en mastère n'a pas été obtenu (attestation de réussite non conforme)."
        });
        complement.Decisions.Add(new ApplicationDecision
        {
            AdminUserId = admin.Id, Action = DecisionAction.DemandeComplement, CreatedAtUtc = now.AddDays(-2),
            Comment = "Merci de remplacer le relevé de notes du bac par un scan lisible."
        });

        // ------------------------------------------------------------ Formations
        TrainingRequest Request(Teacher t, string title, string desc, DateTime start, int minutes, int participants, AcademicGroup[] groups,
            TrainingRequestStatus status, bool projector = true, bool computers = false, bool internet = false, ClassroomType? type = null, int createdDaysAgo = 4)
        {
            var r = new TrainingRequest
            {
                Teacher = t, Title = title, Description = desc, RequestedStart = start, DurationMinutes = minutes, ParticipantCount = participants,
                NeedsProjector = projector, NeedsComputers = computers, NeedsInternet = internet, PreferredRoomType = type, Status = status,
                CreatedAtUtc = now.AddDays(-createdDaysAgo), UpdatedAtUtc = now.AddDays(-createdDaysAgo)
            };
            foreach (var g in groups) r.Groups.Add(new TrainingRequestGroup { Group = g });
            db.TrainingRequests.Add(r);
            return r;
        }
        TrainingSession Schedule(TrainingRequest r, Classroom room, TrainingSessionStatus status = TrainingSessionStatus.Planifiee)
        {
            var s = new TrainingSession
            {
                TrainingRequest = r, Classroom = room, Teacher = r.Teacher, StartsAt = r.RequestedStart, EndsAt = r.RequestedEnd,
                Status = status, CreatedAtUtc = now.AddDays(-2), UpdatedAtUtc = now.AddDays(-2)
            };
            r.ProcessedAtUtc = now.AddDays(-2);
            db.Sessions.Add(s);
            return s;
        }

        var d3 = NextWorkday(today.AddDays(3));
        var d5 = NextWorkday(today.AddDays(5));
        var d8 = NextWorkday(today.AddDays(8));
        var d10 = NextWorkday(today.AddDays(10));
        var past = PreviousWorkday(today.AddDays(-6));

        var git = Request(tBenAli, "Atelier Git et GitHub", "Prise en main de Git : branches, fusion, pull requests et bonnes pratiques de collaboration.",
            d3.AddHours(9), 120, 24, new[] { glsiL2A }, TrainingRequestStatus.Planifiee, true, true, true, ClassroomType.Laboratoire, 6);
        Schedule(git, b201);
        var cyber = Request(tTrabelsi, "Introduction à la cybersécurité", "Panorama des menaces, hygiène numérique et premiers réflexes de sécurité.",
            d5.AddHours(10), 90, 35, new[] { rssL1A, glsiL1A }, TrainingRequestStatus.Planifiee, true, false, true, null, 5);
        Schedule(cyber, a101);
        var report = Request(tBenAli, "Méthodologie de rédaction du rapport de stage", "Structure du rapport, bibliographie et préparation de la soutenance.",
            past.AddHours(14), 120, 25, new[] { glsiL3A }, TrainingRequestStatus.Realisee, true, false, false, null, 14);
        Schedule(report, a101, TrainingSessionStatus.Realisee);

        var docker = Request(tBenAli, "Docker pour les développeurs", "Conteneurisation d'une application web, images, volumes et docker-compose.",
            d8.AddHours(14), 120, 22, new[] { glsiL3A }, TrainingRequestStatus.EnAttente, true, true, true, ClassroomType.Laboratoire, 1);
        docker.Slots.Add(new ProposedTimeSlot { StartsAt = d10.AddHours(9), EndsAt = d10.AddHours(11), Origin = SlotOrigin.Enseignant, CreatedAtUtc = now.AddDays(-1) });

        // Demande en conflit avec l'atelier Git (même groupe, même créneau) : démontre RG3.
        Request(tGharbi, "Python pour l'analyse de données", "Pandas, visualisation et premiers modèles.",
            d3.AddHours(9).AddMinutes(30), 120, 20, new[] { glsiL2A }, TrainingRequestStatus.EnAttente, true, true, true, null, 1);

        var cisco = Request(tTrabelsi, "Préparation à la certification CCNA", "Révision des modules routage et commutation, travaux pratiques sur équipements.",
            d5.AddHours(14), 180, 18, new[] { rssL2A }, TrainingRequestStatus.CreneauPropose, true, true, true, ClassroomType.Laboratoire, 3);
        cisco.Slots.Add(new ProposedTimeSlot
        {
            StartsAt = d8.AddHours(9), EndsAt = d8.AddHours(12), Origin = SlotOrigin.Administration, Classroom = b203,
            Comment = "Le laboratoire réseaux est réservé à la date demandée ; nous proposons ce créneau.", CreatedAtUtc = now.AddDays(-1)
        });
        cisco.AdminComment = "Le laboratoire réseaux est réservé à la date demandée ; nous proposons ce créneau.";

        var visit = Request(tGharbi, "Visite d'entreprise – Data center", "Visite pédagogique d'un centre de données partenaire.",
            d10.AddHours(9), 240, 40, new[] { mdsM1A }, TrainingRequestStatus.Refusee, false, false, false, null, 7);
        visit.AdminComment = "Les sorties pédagogiques relèvent de la direction des études : merci de passer par le formulaire dédié.";
        visit.ProcessedAtUtc = now.AddDays(-5);

        await db.SaveChangesAsync();

        // ------------------------------------------------------------ Notifications & historique
        void Notify(User u, string title, string message, NotificationKind kind, string category, int hoursAgo, bool read = false)
            => db.Notifications.Add(new Notification
            {
                User = u, Title = title, Message = message, Kind = kind, Category = category, CreatedAtUtc = now.AddHours(-hoursAgo), IsRead = read,
                ReadAtUtc = read ? now.AddHours(-hoursAgo + 1) : null
            });
        Notify(yasmine.Item2, "Bienvenue sur ITBS", "Votre compte est vérifié. Complétez votre dossier d'inscription avant la clôture de la période.", NotificationKind.Info, "Compte", 30);
        Notify(karim.Item2, "Pièce refusée – complément demandé", "Votre pièce « Relevé de notes du baccalauréat » a été refusée.\nMotif : Le relevé est illisible (photo floue) : merci de le scanner à nouveau.", NotificationKind.Warning, "Inscription", 48);
        Notify(sarra.Item2, "Inscription validée", $"Félicitations ! Votre inscription est validée. Matricule : {sarraApp.RegistrationNumber}.", NotificationKind.Success, "Inscription", 140, true);
        Notify(sarra.Item2, "Nouvelle formation dans votre calendrier", $"« Atelier Git et GitHub » avec Karim Ben Ali le {d3:dddd dd/MM/yyyy} de 09:00 à 11:00.", NotificationKind.Info, "Formation", 40);
        Notify(omar.Item2, "Dossier reçu", "Votre dossier d'inscription a bien été reçu. Vous serez notifié à chaque étape.", NotificationKind.Success, "Inscription", 24);
        Notify(nour.Item2, "Dossier rejeté", "Votre dossier d'inscription a été rejeté. Consultez le commentaire de l'administration.", NotificationKind.Error, "Inscription", 96);
        Notify(tBenAli.User, "Demande de formation acceptée", $"Votre formation « Atelier Git et GitHub » est planifiée le {d3:dd/MM/yyyy} (B201).", NotificationKind.Success, "Formation", 46, true);
        Notify(tTrabelsi.User, "Nouveau créneau proposé", $"Pour « Préparation à la certification CCNA », l'administration propose le {d8:dd/MM/yyyy} de 09:00 à 12:00 (B203).", NotificationKind.Warning, "Formation", 20);
        Notify(admin, "Nouvelle demande de formation", "Karim Ben Ali demande « Docker pour les développeurs ».", NotificationKind.Info, "Formation", 22);
        Notify(admin, "Nouveau dossier soumis", "Omar HADDAD (RSS) a soumis son dossier.", NotificationKind.Info, "Inscription", 24);

        void Log(User? u, string action, string? type, int? id, string? details, int hoursAgo)
            => db.AuditLogs.Add(new AuditLog { User = u, Action = action, EntityType = type, EntityId = id, Details = details, CreatedAtUtc = now.AddHours(-hoursAgo) });
        Log(omar.Item2, "Dossier soumis", "Application", submitted.Id, null, 24);
        Log(ines.Item2, "Dossier soumis", "Application", review.Id, null, 72);
        Log(admin, "Dossier ouvert – en vérification", "Application", review.Id, null, 26);
        Log(admin, "Pièce acceptée", "Application", review.Id, firstReviewDoc.DocumentType?.Name, 20);
        Log(karim.Item2, "Dossier soumis", "Application", complement.Id, null, 120);
        Log(admin, "Pièce refusée", "Application", complement.Id, "Relevé de notes du baccalauréat : illisible", 48);
        Log(admin, "Décision : Validation", "Application", sarraApp.Id, $"Matricule {sarraApp.RegistrationNumber}", 144);
        Log(admin, "Décision : Rejet", "Application", rejected.Id, "Diplôme de licence non conforme", 96);
        Log(admin, "Demande de formation acceptée – salle affectée", "TrainingRequest", git.Id, "B201 – Labo Info 1", 46);
        Log(admin, "Autre créneau proposé", "TrainingRequest", cisco.Id, "B203 – Labo Réseaux", 20);
        await db.SaveChangesAsync();
        _ = amphi; _ = mehdi; _ = previousPeriod; _ = programs;
    }

    public static DateTime NextWorkday(DateTime d) => d.DayOfWeek == DayOfWeek.Sunday ? d.AddDays(1) : d;
    public static DateTime PreviousWorkday(DateTime d) => d.DayOfWeek == DayOfWeek.Sunday ? d.AddDays(-1) : d;

    /// <summary>Pièce PDF de démonstration clairement marquée « SPÉCIMEN ».</summary>
    /// <summary>Image PNG fictive (portrait stylisé) utilisée pour les pièces « photo » des données de démonstration.</summary>
    public static byte[] SpecimenPng(int width, int height)
    {
        var raw = new byte[(width * 3 + 1) * height];
        int cx = width / 2, headY = height * 2 / 5, headR = width / 5;
        for (var y = 0; y < height; y++)
        {
            var row = y * (width * 3 + 1);
            raw[row] = 0; // filtre « None »
            for (var x = 0; x < width; x++)
            {
                byte r = 226, g = 232, b = 242; // fond clair
                var dx = x - cx; var dy = y - headY;
                var inHead = dx * dx + dy * dy <= headR * headR;
                var shoulderTop = headY + headR + width / 12;
                var inShoulders = y >= shoulderTop && Math.Abs(dx) <= (width / 3) + (y - shoulderTop) / 3;
                if (inHead || inShoulders) { r = 11; g = 31; b = 75; }
                if (x < 8 || y < 8 || x >= width - 8 || y >= height - 8) { r = 47; g = 107; b = 255; }
                var i = row + 1 + x * 3;
                raw[i] = r; raw[i + 1] = g; raw[i + 2] = b;
            }
        }

        using var compressed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw);

        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; header[9] = 2; // 8 bits, RVB
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();

        static void WriteChunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            s.Write(len);
            var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(typeBytes);
            s.Write(data);
            var crc = Crc32(typeBytes.Concat(data).ToArray());
            var crcBytes = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
            s.Write(crcBytes);
        }

        static uint Crc32(byte[] bytes)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var by in bytes)
            {
                crc ^= by;
                for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
            return ~crc;
        }
    }

    public static byte[] SpecimenPdf(string documentName, string studentName, string cinNumber)
    {
        WindowsFontResolver.EnsureRegistered();
        var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        using (var g = XGraphics.FromPdfPage(page))
        {
            var w = page.Width.Point;
            g.DrawRectangle(new XPen(XColor.FromArgb(203, 213, 225), 2), 40, 40, w - 80, 360);
            g.DrawString("SPÉCIMEN – DOCUMENT DE DÉMONSTRATION", new XFont(WindowsFontResolver.Family, 16, XFontStyleEx.Bold),
                new XSolidBrush(XColor.FromArgb(185, 28, 28)), new XRect(40, 70, w - 80, 24), XStringFormats.TopCenter);
            g.DrawString(documentName, new XFont(WindowsFontResolver.Family, 22, XFontStyleEx.Bold), new XSolidBrush(XColor.FromArgb(11, 31, 75)),
                new XRect(40, 140, w - 80, 30), XStringFormats.TopCenter);
            g.DrawString($"Titulaire : {studentName}", new XFont(WindowsFontResolver.Family, 13, XFontStyleEx.Regular), XBrushes.Black,
                new XRect(40, 210, w - 80, 20), XStringFormats.TopCenter);
            g.DrawString($"CIN : {cinNumber}", new XFont(WindowsFontResolver.Family, 13, XFontStyleEx.Regular), XBrushes.Black,
                new XRect(40, 236, w - 80, 20), XStringFormats.TopCenter);
            g.DrawString("Données fictives générées pour la démonstration du logiciel ITBS.", new XFont(WindowsFontResolver.Family, 10, XFontStyleEx.Regular),
                new XSolidBrush(XColor.FromArgb(100, 116, 139)), new XRect(40, 340, w - 80, 16), XStringFormats.TopCenter);
        }
        using var ms = new MemoryStream();
        doc.Save(ms, false);
        return ms.ToArray();
    }
}
