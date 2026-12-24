using ITBS.Application.Validators;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;

namespace ITBS.UnitTests;

public class TimeRangeTests
{
    private static readonly DateTime D = new(2026, 12, 10);

    [Theory]
    [InlineData(9, 11, 10, 12, true)]   // chevauchement partiel
    [InlineData(9, 12, 10, 11, true)]   // inclusion
    [InlineData(10, 11, 9, 12, true)]   // inclus dans l'autre
    [InlineData(9, 10, 10, 11, false)]  // bout à bout : autorisé
    [InlineData(11, 12, 9, 11, false)]  // bout à bout inversé
    [InlineData(8, 9, 14, 16, false)]   // disjoints
    public void Overlaps_detects_conflicts_but_allows_adjacent_slots(int aS, int aE, int bS, int bE, bool expected)
        => Assert.Equal(expected, TimeRange.Overlaps(D.AddHours(aS), D.AddHours(aE), D.AddHours(bS), D.AddHours(bE)));

    [Fact]
    public void EnsureValid_rejects_end_before_start()
    {
        var ex = Assert.Throws<BusinessRuleException>(() => TimeRange.EnsureValid(D.AddHours(10), D.AddHours(10)));
        Assert.Equal("CRENEAU_INVALIDE", ex.Code);
    }
}

public class ApplicationRulesTests
{
    private static ProgramDocumentRequirement Req(int typeId, bool mandatory = true)
        => new() { DocumentTypeId = typeId, IsMandatory = mandatory, DocumentType = new DocumentType { Id = typeId, Name = $"Pièce {typeId}" } };

    private static ApplicationDocument Doc(int typeId, DocumentStatus status, bool current = true)
        => new() { DocumentTypeId = typeId, Status = status, IsCurrent = current };

    [Fact]
    public void Approval_requires_every_mandatory_document_accepted()
    {
        var reqs = new[] { Req(1), Req(2), Req(3, mandatory: false) };
        var docs = new[] { Doc(1, DocumentStatus.Accepte), Doc(2, DocumentStatus.Accepte) };
        Assert.Empty(ApplicationRules.ApprovalBlockers(reqs, docs, ApplicationType.NouvelleInscription));
    }

    [Theory]
    [InlineData(DocumentStatus.Envoye)]
    [InlineData(DocumentStatus.Refuse)]
    public void Pending_or_refused_mandatory_document_blocks_approval(DocumentStatus status)
    {
        var blockers = ApplicationRules.ApprovalBlockers(new[] { Req(1), Req(2) },
            new[] { Doc(1, DocumentStatus.Accepte), Doc(2, status) }, ApplicationType.NouvelleInscription);
        Assert.Single(blockers);
        Assert.StartsWith("Pièce 2", blockers[0]);
    }

    [Fact]
    public void Missing_mandatory_document_blocks_approval()
        => Assert.Single(ApplicationRules.ApprovalBlockers(new[] { Req(1), Req(2) },
            new[] { Doc(1, DocumentStatus.Accepte) }, ApplicationType.NouvelleInscription));

    [Fact]
    public void Refused_optional_document_also_blocks_approval()
        => Assert.Single(ApplicationRules.ApprovalBlockers(new[] { Req(1), Req(9, mandatory: false) },
            new[] { Doc(1, DocumentStatus.Accepte), Doc(9, DocumentStatus.Refuse) }, ApplicationType.NouvelleInscription));

    [Fact]
    public void Only_the_current_version_of_a_document_counts()
    {
        var docs = new[] { Doc(1, DocumentStatus.Refuse, current: false), Doc(1, DocumentStatus.Accepte) };
        Assert.Empty(ApplicationRules.ApprovalBlockers(new[] { Req(1) }, docs, ApplicationType.NouvelleInscription));
        Assert.Equal(DocumentStatus.Accepte, ApplicationRules.StatusOf(1, docs));
    }

    [Fact]
    public void Requirement_restricted_to_reregistration_is_ignored_for_new_registration()
    {
        var req = Req(1);
        req.AppliesTo = ApplicationType.Reinscription;
        Assert.Empty(ApplicationRules.ApprovalBlockers(new[] { req }, Array.Empty<ApplicationDocument>(), ApplicationType.NouvelleInscription));
        Assert.Single(ApplicationRules.ApprovalBlockers(new[] { req }, Array.Empty<ApplicationDocument>(), ApplicationType.Reinscription));
    }

    [Fact]
    public void Submission_is_blocked_by_missing_or_refused_mandatory_documents_only()
    {
        var missing = ApplicationRules.MissingForSubmission(new[] { Req(1), Req(2), Req(3), Req(4, false) },
            new[] { Doc(1, DocumentStatus.Envoye), Doc(2, DocumentStatus.Refuse) }, ApplicationType.NouvelleInscription);
        Assert.Equal(new[] { "Pièce 2", "Pièce 3" }, missing);
    }

    [Theory]
    [InlineData(ApplicationStatus.Brouillon, ApplicationStatus.Soumis, true)]
    [InlineData(ApplicationStatus.EnVerification, ApplicationStatus.ComplementDemande, true)]
    [InlineData(ApplicationStatus.ComplementDemande, ApplicationStatus.Soumis, true)]
    [InlineData(ApplicationStatus.Brouillon, ApplicationStatus.Valide, false)]
    [InlineData(ApplicationStatus.Valide, ApplicationStatus.Rejete, false)]
    [InlineData(ApplicationStatus.Rejete, ApplicationStatus.Soumis, false)]
    public void Status_transitions(ApplicationStatus from, ApplicationStatus to, bool allowed)
        => Assert.Equal(allowed, ApplicationRules.CanTransition(from, to));

    [Fact]
    public void Student_edits_only_drafts_and_completion_requests()
    {
        var editable = Enum.GetValues<ApplicationStatus>().Where(ApplicationRules.StudentCanEdit);
        Assert.Equal(new[] { ApplicationStatus.Brouillon, ApplicationStatus.ComplementDemande }, editable);
    }
}

public class TrainingRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0);

    [Fact]
    public void RG4_requires_the_configured_lead_time()
    {
        Assert.True(TrainingRules.RespectsLeadTime(Now, Now.AddHours(48), 48));
        Assert.False(TrainingRules.RespectsLeadTime(Now, Now.AddHours(47).AddMinutes(59), 48));
        Assert.True(TrainingRules.RespectsLeadTime(Now, Now.AddHours(24), 24));
        var ex = Assert.Throws<BusinessRuleException>(() => TrainingRules.EnsureLeadTime(Now, Now.AddHours(2), 48));
        Assert.Equal("RG4_DELAI", ex.Code);
    }

    [Fact]
    public void RG2_capacity()
    {
        var room = new Classroom { Capacity = 24 };
        Assert.True(TrainingRules.HasCapacity(room, 24));
        Assert.False(TrainingRules.HasCapacity(room, 25));
    }

    [Fact]
    public void Equipment_matching()
    {
        var lab = new Classroom { HasProjector = true, HasComputers = true, HasInternet = false, Type = ClassroomType.Laboratoire };
        Assert.True(TrainingRules.HasEquipment(lab, true, true, false, ClassroomType.Laboratoire));
        Assert.False(TrainingRules.HasEquipment(lab, false, false, true, null));
        Assert.False(TrainingRules.HasEquipment(lab, false, false, false, ClassroomType.Amphitheatre));
    }

    [Theory]
    [InlineData(TrainingRequestStatus.EnAttente, TrainingRequestStatus.Planifiee, true)]
    [InlineData(TrainingRequestStatus.CreneauPropose, TrainingRequestStatus.Planifiee, true)]
    [InlineData(TrainingRequestStatus.CreneauPropose, TrainingRequestStatus.Refusee, true)]
    [InlineData(TrainingRequestStatus.Planifiee, TrainingRequestStatus.Realisee, true)]
    [InlineData(TrainingRequestStatus.Refusee, TrainingRequestStatus.Planifiee, false)]
    [InlineData(TrainingRequestStatus.Realisee, TrainingRequestStatus.Annulee, false)]
    public void Request_transitions(TrainingRequestStatus from, TrainingRequestStatus to, bool allowed)
        => Assert.Equal(allowed, TrainingRules.CanTransition(from, to));

    [Fact]
    public void Teacher_can_edit_only_pending_requests()
    {
        Assert.True(TrainingRules.TeacherCanEdit(TrainingRequestStatus.EnAttente));
        Assert.False(TrainingRules.TeacherCanEdit(TrainingRequestStatus.Planifiee));
        Assert.True(TrainingRules.TeacherCanCancel(TrainingRequestStatus.CreneauPropose));
        Assert.False(TrainingRules.TeacherCanCancel(TrainingRequestStatus.Planifiee));
    }
}

public class ValidatorTests
{
    [Theory]
    [InlineData("12345678", true)]
    [InlineData("1234567", false)]
    [InlineData("1234567a", false)]
    public void Cin_has_eight_digits(string cin, bool valid)
        => Assert.Equal(valid, Rules.CinRegex.IsMatch(cin));

    [Theory]
    [InlineData("22 111 111", "+21622111111")]
    [InlineData("+216 22111111", "+21622111111")]
    [InlineData("0021622111111", "+21622111111")]
    public void Phone_is_normalized(string input, string expected) => Assert.Equal(expected, Rules.NormalizePhone(input));

    [Fact]
    public void Weak_passwords_are_rejected()
    {
        var v = new RegisterRequestValidator();
        var weak = new RegisterRequest { Cin = "12345678", FirstName = "Test", LastName = "Fictif", Email = "test@exemple.tn", Phone = "22111111", Password = "abc", ConfirmPassword = "abc" };
        var result = v.Validate(weak);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(RegisterRequest.Password));
    }
}
