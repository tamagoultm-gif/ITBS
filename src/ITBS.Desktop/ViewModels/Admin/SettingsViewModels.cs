using System.Collections.ObjectModel;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;

namespace ITBS.Desktop.ViewModels.Admin;

/// <summary>Ligne de l'éditeur « pièces exigées » d'une filière.</summary>
public partial class RequirementRow : ObservableObject
{
    public RequirementRow(DocumentTypeDto type, RequirementDto? existing)
    {
        Type = type;
        _isRequired = existing is not null;
        _isMandatory = existing?.IsMandatory ?? true;
        _appliesTo = existing?.AppliesTo;
    }

    public DocumentTypeDto Type { get; }
    [ObservableProperty] private bool _isRequired;
    [ObservableProperty] private bool _isMandatory;
    [ObservableProperty] private ApplicationType? _appliesTo;
}

/// <summary>Paramétrage : filières, niveaux, groupes, périodes, types de pièces et paramètres système (BF-SA2 à BF-SA6).</summary>
public partial class SettingsViewModel : PageViewModel
{
    private const string Base = "api/admin/parametrage";

    public SettingsViewModel()
    {
        Title = "Paramétrage";
    }

    public ObservableCollection<ProgramDto> Programs { get; } = new();
    public ObservableCollection<LevelDto> Levels { get; } = new();
    public ObservableCollection<GroupDto> Groups { get; } = new();
    public ObservableCollection<PeriodDto> Periods { get; } = new();
    public ObservableCollection<DocumentTypeDto> DocumentTypes { get; } = new();
    public ObservableCollection<Selectable<LevelDto>> ProgramLevelChoices { get; } = new();
    public ObservableCollection<RequirementRow> Requirements { get; } = new();

    public List<Option<ApplicationType?>> AppliesToOptions { get; } = new()
    {
        new(null, "Tous les dossiers"), new(ApplicationType.NouvelleInscription, "Nouvelle inscription"), new(ApplicationType.Reinscription, "Réinscription")
    };

    [ObservableProperty] private int _selectedTab;
    public bool IsSuperAdmin => Session.IsSuperAdmin;

    // ---- Filières
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgram))]
    private ProgramDto? _selectedProgram;
    [ObservableProperty] private ProgramSaveRequest? _programEditor;
    [ObservableProperty] private int? _programEditingId;
    public bool HasProgram => SelectedProgram is not null;

    // ---- Niveaux
    [ObservableProperty] private LevelSaveRequest? _levelEditor;
    [ObservableProperty] private int? _levelEditingId;

    // ---- Groupes
    [ObservableProperty] private GroupSaveRequest? _groupEditor;
    [ObservableProperty] private int? _groupEditingId;

    // ---- Périodes
    [ObservableProperty] private PeriodSaveRequest? _periodEditor;
    [ObservableProperty] private int? _periodEditingId;

    // ---- Types de pièces
    [ObservableProperty] private DocumentTypeSaveRequest? _documentTypeEditor;
    [ObservableProperty] private int? _documentTypeEditingId;

    // ---- Système
    [ObservableProperty] private SystemSettingsDto? _systemSettings;

    protected override async Task OnLoadAsync()
    {
        await ReloadProgramsAsync();
        Fill(Levels, await Api.GetAsync<List<LevelDto>>($"{Base}/niveaux"));
        Fill(Groups, await Api.GetAsync<List<GroupDto>>($"{Base}/groupes"));
        Fill(Periods, await Api.GetAsync<List<PeriodDto>>($"{Base}/periodes"));
        Fill(DocumentTypes, await Api.GetAsync<List<DocumentTypeDto>>($"{Base}/types-pieces"));
        SystemSettings = await Api.GetAsync<SystemSettingsDto>($"{Base}/systeme");
        if (SelectedProgram is not null) await LoadRequirementsAsync(SelectedProgram);
    }

    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }

    private async Task ReloadProgramsAsync()
    {
        var keep = SelectedProgram?.Id;
        Fill(Programs, await Api.GetAsync<List<ProgramDto>>($"{Base}/filieres"));
        SelectedProgram = Programs.FirstOrDefault(p => p.Id == keep) ?? Programs.FirstOrDefault();
    }

    private static string Errors(IEnumerable<string> errors) => string.Join("\n", errors.Select(e => "• " + e));

    // ============================================================ Filières

    partial void OnSelectedProgramChanged(ProgramDto? value)
    {
        Requirements.Clear();
        if (value is not null && !IsLoading) _ = ExecuteAsync(() => LoadRequirementsAsync(value));
    }

    private async Task LoadRequirementsAsync(ProgramDto program)
    {
        var existing = await Api.GetAsync<List<RequirementDto>>($"{Base}/filieres/{program.Id}/pieces");
        if (SelectedProgram?.Id != program.Id) return;
        Requirements.Clear();
        foreach (var t in DocumentTypes.Where(t => t.IsActive || existing.Any(e => e.DocumentTypeId == t.Id)))
            Requirements.Add(new RequirementRow(t, existing.FirstOrDefault(e => e.DocumentTypeId == t.Id && e.IsRequired)));
    }

    [RelayCommand]
    private void NewProgram()
    {
        ProgramEditingId = null;
        ProgramEditor = new ProgramSaveRequest();
        Fill(ProgramLevelChoices, Levels.Where(l => l.IsActive).Select(l => new Selectable<LevelDto>(l)));
    }

    [RelayCommand]
    private void EditProgram()
    {
        if (SelectedProgram is not { } p) return;
        ProgramEditingId = p.Id;
        ProgramEditor = new ProgramSaveRequest { Code = p.Code, Name = p.Name, Description = p.Description, Department = p.Department, IsActive = p.IsActive };
        Fill(ProgramLevelChoices, Levels.Select(l => new Selectable<LevelDto>(l, p.Levels.Any(x => x.Id == l.Id))));
    }

    [RelayCommand] private void CloseProgramEditor() => ProgramEditor = null;

    [RelayCommand]
    private async Task SaveProgram()
    {
        if (ProgramEditor is not { } e) return;
        e.LevelIds = ProgramLevelChoices.Where(c => c.IsSelected).Select(c => c.Item.Id).ToList();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(e.Code)) errors.Add("Le code de la filière est obligatoire.");
        if (string.IsNullOrWhiteSpace(e.Name)) errors.Add("Le libellé de la filière est obligatoire.");
        if (e.LevelIds.Count == 0) errors.Add("Sélectionnez au moins un niveau proposé.");
        if (errors.Count > 0) { await Dialogs.ShowErrorAsync("Formulaire incomplet", Errors(errors)); return; }
        var id = ProgramEditingId;
        ProgramDto? saved = null;
        var ok = await ExecuteAsync(async () =>
            saved = id is { } x ? await Api.PutAsync<ProgramDto>($"{Base}/filieres/{x}", e) : await Api.PostAsync<ProgramDto>($"{Base}/filieres", e),
            id is null ? "Filière créée." : "Filière mise à jour.");
        if (!ok) return;
        ProgramEditor = null;
        await ExecuteAsync(async () =>
        {
            await ReloadProgramsAsync();
            SelectedProgram = Programs.FirstOrDefault(p => p.Id == saved!.Id) ?? SelectedProgram;
        });
    }

    [RelayCommand]
    private async Task SaveRequirements()
    {
        if (SelectedProgram is not { } p) return;
        var request = new RequirementsSaveRequest
        {
            Items = Requirements.Where(r => r.IsRequired)
                .Select(r => new RequirementItem { DocumentTypeId = r.Type.Id, IsMandatory = r.IsMandatory, AppliesTo = r.AppliesTo }).ToList()
        };
        if (request.Items.Count == 0 &&
            !await Dialogs.ConfirmAsync("Aucune pièce exigée", $"Aucune pièce ne sera demandée pour la filière {p.Code}. Continuer ?", "Enregistrer")) return;
        await ExecuteAsync(async () =>
        {
            await Api.PutAsync<List<RequirementDto>>($"{Base}/filieres/{p.Id}/pieces", request);
            await LoadRequirementsAsync(p);
        }, $"Pièces exigées pour {p.Code} enregistrées. Elles s'appliquent aux dossiers en cours de saisie.");
    }

    // ============================================================ Niveaux

    [RelayCommand]
    private void NewLevel()
    {
        LevelEditingId = null;
        LevelEditor = new LevelSaveRequest { Order = Levels.Select(l => l.Order).DefaultIfEmpty(0).Max() + 1 };
    }

    [RelayCommand]
    private void EditLevel(LevelDto l)
    {
        LevelEditingId = l.Id;
        LevelEditor = new LevelSaveRequest { Code = l.Code, Name = l.Name, Order = l.Order, IsActive = l.IsActive };
    }

    [RelayCommand] private void CloseLevelEditor() => LevelEditor = null;

    [RelayCommand]
    private async Task SaveLevel()
    {
        if (LevelEditor is not { } e) return;
        if (string.IsNullOrWhiteSpace(e.Code) || string.IsNullOrWhiteSpace(e.Name))
        {
            await Dialogs.ShowErrorAsync("Formulaire incomplet", "Le code et le libellé du niveau sont obligatoires.");
            return;
        }
        var id = LevelEditingId;
        var ok = await ExecuteAsync(async () =>
        {
            _ = id is { } x ? await Api.PutAsync<LevelDto>($"{Base}/niveaux/{x}", e) : await Api.PostAsync<LevelDto>($"{Base}/niveaux", e);
            Fill(Levels, await Api.GetAsync<List<LevelDto>>($"{Base}/niveaux"));
        }, id is null ? "Niveau créé." : "Niveau mis à jour.");
        if (ok) LevelEditor = null;
    }

    // ============================================================ Groupes

    public ObservableCollection<LevelDto> GroupLevelOptions { get; } = new();

    partial void OnGroupEditorChanged(GroupSaveRequest? value) => RefreshGroupLevels();

    [RelayCommand]
    private void RefreshGroupLevels()
    {
        GroupLevelOptions.Clear();
        if (GroupEditor is null) return;
        var program = Programs.FirstOrDefault(p => p.Id == GroupEditor.ProgramId);
        foreach (var l in program?.Levels ?? Levels.ToList()) GroupLevelOptions.Add(l);
    }

    [RelayCommand]
    private void NewGroup()
    {
        GroupEditingId = null;
        GroupEditor = new GroupSaveRequest
        {
            ProgramId = SelectedProgram?.Id ?? Programs.FirstOrDefault()?.Id ?? 0,
            AcademicYear = Periods.FirstOrDefault(p => p.IsActive)?.AcademicYear ?? ""
        };
    }

    [RelayCommand]
    private void EditGroup(GroupDto g)
    {
        GroupEditingId = g.Id;
        GroupEditor = new GroupSaveRequest
        {
            Name = g.Name, ProgramId = g.ProgramId, LevelId = g.LevelId, AcademicYear = g.AcademicYear, Capacity = g.Capacity, IsActive = g.IsActive
        };
    }

    [RelayCommand] private void CloseGroupEditor() => GroupEditor = null;

    [RelayCommand]
    private async Task SaveGroup()
    {
        if (GroupEditor is not { } e) return;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(e.Name)) errors.Add("Le nom du groupe est obligatoire.");
        if (e.ProgramId <= 0) errors.Add("Choisissez la filière.");
        if (e.LevelId <= 0) errors.Add("Choisissez le niveau.");
        if (string.IsNullOrWhiteSpace(e.AcademicYear)) errors.Add("L'année universitaire est obligatoire (ex. 2026-2027).");
        if (e.Capacity <= 0) errors.Add("La capacité doit être positive.");
        if (errors.Count > 0) { await Dialogs.ShowErrorAsync("Formulaire incomplet", Errors(errors)); return; }
        var id = GroupEditingId;
        var ok = await ExecuteAsync(async () =>
        {
            _ = id is { } x ? await Api.PutAsync<GroupDto>($"{Base}/groupes/{x}", e) : await Api.PostAsync<GroupDto>($"{Base}/groupes", e);
            Fill(Groups, await Api.GetAsync<List<GroupDto>>($"{Base}/groupes"));
        }, id is null ? "Groupe créé." : "Groupe mis à jour.");
        if (ok) GroupEditor = null;
    }

    // ============================================================ Périodes

    [RelayCommand]
    private void NewPeriod()
    {
        PeriodEditingId = null;
        var year = DateTime.Today.Month >= 7 ? DateTime.Today.Year : DateTime.Today.Year - 1;
        PeriodEditor = new PeriodSaveRequest
        {
            AcademicYear = $"{year}-{year + 1}", Name = "Inscriptions", OpensAt = DateTime.Today, ClosesAt = DateTime.Today.AddMonths(1), IsActive = false
        };
    }

    [RelayCommand]
    private void EditPeriod(PeriodDto p)
    {
        PeriodEditingId = p.Id;
        PeriodEditor = new PeriodSaveRequest { AcademicYear = p.AcademicYear, Name = p.Name, OpensAt = p.OpensAt, ClosesAt = p.ClosesAt, IsActive = p.IsActive };
    }

    [RelayCommand] private void ClosePeriodEditor() => PeriodEditor = null;

    [RelayCommand]
    private async Task SavePeriod()
    {
        if (PeriodEditor is not { } e) return;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(e.AcademicYear)) errors.Add("L'année universitaire est obligatoire.");
        if (string.IsNullOrWhiteSpace(e.Name)) errors.Add("Le nom de la période est obligatoire.");
        if (e.ClosesAt <= e.OpensAt) errors.Add("La date de clôture doit être postérieure à la date d'ouverture.");
        if (errors.Count > 0) { await Dialogs.ShowErrorAsync("Formulaire incomplet", Errors(errors)); return; }
        if (e.IsActive && Periods.Any(p => p.IsActive && p.Id != PeriodEditingId) &&
            !await Dialogs.ConfirmAsync("Activer la période", "Une autre période est active : elle sera désactivée. Continuer ?", "Activer")) return;
        e.ClosesAt = e.ClosesAt.Date.AddDays(1).AddSeconds(-1);
        var id = PeriodEditingId;
        var ok = await ExecuteAsync(async () =>
        {
            _ = id is { } x ? await Api.PutAsync<PeriodDto>($"{Base}/periodes/{x}", e) : await Api.PostAsync<PeriodDto>($"{Base}/periodes", e);
            Fill(Periods, await Api.GetAsync<List<PeriodDto>>($"{Base}/periodes"));
        }, id is null ? "Période créée." : "Période mise à jour.");
        if (ok) PeriodEditor = null;
    }

    // ============================================================ Types de pièces

    [RelayCommand]
    private void NewDocumentType()
    {
        DocumentTypeEditingId = null;
        DocumentTypeEditor = new DocumentTypeSaveRequest { MaxSizeMb = SystemSettings?.MaxUploadSizeMb ?? 5 };
    }

    [RelayCommand]
    private void EditDocumentType(DocumentTypeDto t)
    {
        DocumentTypeEditingId = t.Id;
        DocumentTypeEditor = new DocumentTypeSaveRequest
        {
            Code = t.Code, Name = t.Name, Description = t.Description, AcceptedFormats = t.AcceptedFormats, MaxSizeMb = t.MaxSizeMb, IsActive = t.IsActive
        };
    }

    [RelayCommand] private void CloseDocumentTypeEditor() => DocumentTypeEditor = null;

    [RelayCommand]
    private async Task SaveDocumentType()
    {
        if (DocumentTypeEditor is not { } e) return;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(e.Code)) errors.Add("Le code est obligatoire.");
        if (string.IsNullOrWhiteSpace(e.Name)) errors.Add("Le libellé est obligatoire.");
        if (string.IsNullOrWhiteSpace(e.AcceptedFormats)) errors.Add("Indiquez au moins un format accepté (pdf, jpg, png).");
        if (e.MaxSizeMb is <= 0 or > 25) errors.Add("La taille maximale doit être comprise entre 1 et 25 Mo.");
        if (errors.Count > 0) { await Dialogs.ShowErrorAsync("Formulaire incomplet", Errors(errors)); return; }
        var id = DocumentTypeEditingId;
        var ok = await ExecuteAsync(async () =>
        {
            _ = id is { } x ? await Api.PutAsync<DocumentTypeDto>($"{Base}/types-pieces/{x}", e) : await Api.PostAsync<DocumentTypeDto>($"{Base}/types-pieces", e);
            Fill(DocumentTypes, await Api.GetAsync<List<DocumentTypeDto>>($"{Base}/types-pieces"));
        }, id is null ? "Type de pièce créé." : "Type de pièce mis à jour.");
        if (ok) DocumentTypeEditor = null;
    }

    // ============================================================ Système

    [RelayCommand]
    private async Task SaveSystem()
    {
        if (SystemSettings is null) return;
        if (!IsSuperAdmin)
        {
            await Dialogs.ShowErrorAsync("Accès réservé", "Seul le super-administrateur peut modifier les paramètres système.");
            return;
        }
        var s = SystemSettings;
        var ok = await ExecuteAsync(async () => SystemSettings = await Api.PutAsync<SystemSettingsDto>($"{Base}/systeme", s), "Paramètres système enregistrés.");
        if (!ok) SystemSettings = await Api.GetAsync<SystemSettingsDto>($"{Base}/systeme");
    }
}

/// <summary>Gestion des comptes (super-administrateur) : administrateurs, enseignants, rôles, activation (BF-SA1).</summary>
public partial class UsersViewModel : PageViewModel
{
    public UsersViewModel()
    {
        Title = "Utilisateurs";
    }

    public ObservableCollection<UserListItemDto> Users { get; } = new();

    public List<Option<UserRole?>> RoleFilterOptions { get; } =
        new[] { new Option<UserRole?>(null, "Tous les rôles") }
            .Concat(Enum.GetValues<UserRole>().Select(r => new Option<UserRole?>(r, r.ToLabel())))
            .ToList();

    public List<Option<bool?>> ActiveOptions { get; } = new() { new(null, "Tous"), new(true, "Actifs"), new(false, "Désactivés") };

    public List<Option<UserRole>> StaffRoles { get; } = new[] { UserRole.Teacher, UserRole.Admin, UserRole.SuperAdmin }
        .Select(r => new Option<UserRole>(r, r.ToLabel())).ToList();

    [ObservableProperty] private string? _search;
    [ObservableProperty] private UserRole? _roleFilter;
    [ObservableProperty] private bool? _activeFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanEditSelected))]
    private UserListItemDto? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    private StaffUserSaveRequest? _editor;

    [ObservableProperty] private int? _editingId;

    public bool HasSelection => Selected is not null;
    public bool CanEditSelected => Selected is not null && Selected.Role != UserRole.Student;
    public bool IsEditing => Editor is not null;
    public string EditorTitle => EditingId is null ? "Nouveau compte" : "Modifier le compte";
    public string PasswordHint => EditingId is null
        ? "Mot de passe initial (obligatoire, à communiquer à l'utilisateur)"
        : "Nouveau mot de passe (laisser vide pour ne pas le changer)";

    protected override async Task OnLoadAsync()
    {
        var keep = Selected?.Id;
        var list = await Api.GetAsync<List<UserListItemDto>>(Query.Build("api/superadmin/utilisateurs",
            ("search", Search), ("role", RoleFilter), ("isActive", ActiveFilter)));
        Users.Clear();
        foreach (var u in list) Users.Add(u);
        IsEmpty = Users.Count == 0;
        Selected = Users.FirstOrDefault(u => u.Id == keep) ?? Users.FirstOrDefault();
    }

    partial void OnRoleFilterChanged(UserRole? value) => _ = LoadAsync(true);
    partial void OnActiveFilterChanged(bool? value) => _ = LoadAsync(true);
    [RelayCommand] private Task ApplySearch() => LoadAsync(true);

    [RelayCommand]
    private void New()
    {
        EditingId = null;
        Editor = new StaffUserSaveRequest { Role = UserRole.Teacher, Password = GeneratePassword() };
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(PasswordHint));
    }

    [RelayCommand]
    private void Edit()
    {
        if (Selected is not { } u || u.Role == UserRole.Student) return;
        EditingId = u.Id;
        Editor = new StaffUserSaveRequest
        {
            Role = u.Role, Email = u.Email ?? "", Phone = u.Phone, FirstName = u.FirstName, LastName = u.LastName,
            Department = u.Department, Matricule = u.Matricule, Position = u.Position, IsActive = u.IsActive
        };
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(PasswordHint));
    }

    [RelayCommand] private void CloseEditor() => Editor = null;

    [RelayCommand]
    private void GenerateNewPassword()
    {
        if (Editor is null) return;
        Editor.Password = GeneratePassword();
        var e = Editor;
        Editor = null;
        Editor = e;
    }

    private static string GeneratePassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnopqrstuvwxyz", digits = "23456789", symbols = "@#$%&*!?";
        var all = upper + lower + digits + symbols;
        var chars = new List<char>
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)], lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)], symbols[RandomNumberGenerator.GetInt32(symbols.Length)]
        };
        while (chars.Count < 12) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        return new string(chars.OrderBy(_ => RandomNumberGenerator.GetInt32(1000)).ToArray());
    }

    [RelayCommand]
    private async Task Save()
    {
        if (Editor is not { } e) return;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(e.FirstName) || string.IsNullOrWhiteSpace(e.LastName)) errors.Add("Le prénom et le nom sont obligatoires.");
        if (string.IsNullOrWhiteSpace(e.Email) || !e.Email.Contains('@')) errors.Add("Une adresse e-mail valide est obligatoire.");
        if (EditingId is null && string.IsNullOrWhiteSpace(e.Password)) errors.Add("Le mot de passe initial est obligatoire.");
        if (errors.Count > 0) { await Dialogs.ShowErrorAsync("Formulaire incomplet", string.Join("\n", errors.Select(x => "• " + x))); return; }
        if (string.IsNullOrWhiteSpace(e.Password)) e.Password = null;
        var id = EditingId;
        UserListItemDto? saved = null;
        var ok = await ExecuteAsync(async () =>
            saved = id is { } x ? await Api.PutAsync<UserListItemDto>($"api/superadmin/utilisateurs/{x}", e) : await Api.PostAsync<UserListItemDto>("api/superadmin/utilisateurs", e),
            id is null ? "Compte créé. Communiquez le mot de passe initial à l'utilisateur par un canal sûr." : "Compte mis à jour.");
        if (!ok) return;
        Editor = null;
        await LoadAsync(true);
        Selected = Users.FirstOrDefault(u => u.Id == saved!.Id) ?? Selected;
    }

    [RelayCommand]
    private async Task ToggleActivation()
    {
        if (Selected is not { } u) return;
        var activate = !u.IsActive;
        if (!await Dialogs.ConfirmAsync(activate ? "Réactiver le compte" : "Désactiver le compte",
                activate ? $"Réactiver le compte de {u.FullName} ?" : $"Désactiver le compte de {u.FullName} ? Ses sessions ouvertes seront immédiatement révoquées.",
                activate ? "Réactiver" : "Désactiver", danger: !activate)) return;
        var ok = await ExecuteAsync(() => Api.PostAsync<UserListItemDto>($"api/superadmin/utilisateurs/{u.Id}/activation", new ActivationRequest { IsActive = activate }),
            activate ? "Compte réactivé." : "Compte désactivé.");
        if (ok) await LoadAsync(true);
    }
}
