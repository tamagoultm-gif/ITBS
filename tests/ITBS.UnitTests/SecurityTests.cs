using System.Security.Cryptography;
using ITBS.Application.Abstractions;
using ITBS.Application.Services;
using ITBS.Contracts;
using ITBS.Domain.Rules;
using ITBS.Infrastructure.FileStorage;
using ITBS.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ITBS.UnitTests;

public class EncryptedStorageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "itbs-storage-" + Guid.NewGuid().ToString("N"));

    private EncryptedFileStorage Create() => new(Options.Create(new StorageOptions
    {
        RootPath = Path.Combine(_dir, "documents"),
        EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    }), NullLogger<EncryptedFileStorage>.Instance);

    [Fact]
    public async Task Files_are_encrypted_at_rest_and_round_trip()
    {
        var storage = Create();
        var content = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 relevé de notes confidentiel – CIN 00000000");
        var key = await storage.SaveAsync(content, "pdf");

        var onDisk = await File.ReadAllBytesAsync(Directory.GetFiles(Path.Combine(_dir, "documents"), "*", SearchOption.AllDirectories).Single());
        Assert.DoesNotContain("relevé", System.Text.Encoding.UTF8.GetString(onDisk));
        Assert.NotEqual(content, onDisk);
        Assert.Equal(content, await storage.ReadAsync(key));
        Assert.DoesNotContain("releve", key);   // nom opaque
    }

    [Fact]
    public async Task Tampered_files_are_detected()
    {
        var storage = Create();
        var key = await storage.SaveAsync(new byte[] { 1, 2, 3, 4, 5 }, "pdf");
        var file = Directory.GetFiles(Path.Combine(_dir, "documents"), "*", SearchOption.AllDirectories).Single();
        var bytes = await File.ReadAllBytesAsync(file);
        bytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(file, bytes);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => storage.ReadAsync(key));
    }

    [Fact]
    public async Task Path_traversal_is_refused()
        => await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Create().ReadAsync("../../keys/storage.key"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

public class PasswordHashingTests
{
    [Fact]
    public void BCrypt_hashes_are_salted_and_verifiable()
    {
        var hasher = new BCryptPasswordHasher();
        var a = hasher.Hash("Etudiant@2026");
        var b = hasher.Hash("Etudiant@2026");
        Assert.NotEqual(a, b);
        Assert.StartsWith("$2", a);
        Assert.True(hasher.Verify("Etudiant@2026", a));
        Assert.False(hasher.Verify("etudiant@2026", a));
    }
}

public class AuthFlowTests : IAsyncLifetime
{
    private TestHost _host = null!;
    public async Task InitializeAsync() => _host = await TestHost.CreateAsync(demo: false);
    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static RegisterRequest NewStudent() => new()
    {
        Cin = "90000001", FirstName = "Test", LastName = "Fictif", Email = "test.fictif@exemple.tn",
        Phone = "22 000 001", Password = "Motdepasse1!", ConfirmPassword = "Motdepasse1!", OtpChannel = OtpChannel.Email
    };

    [Fact]
    public async Task Registration_requires_otp_verification_before_login()
    {
        var sent = await _host.RunAsync<AuthService, OtpSentResponse>(s => s.RegisterAsync(NewStudent()));
        Assert.NotNull(sent.DevelopmentCode);   // aucun fournisseur configuré + mode développement

        var notVerified = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, AuthResponse>(s =>
            s.LoginAsync(new LoginRequest { Identifier = "90000001", Password = "Motdepasse1!" })));
        Assert.NotEqual("IDENTIFIANTS_INVALIDES", notVerified.Code);

        await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, AuthResponse>(s =>
            s.VerifyAccountAsync(new VerifyOtpRequest { Identifier = "90000001", Code = "000000" == sent.DevelopmentCode ? "111111" : "000000" })));

        var auth = await _host.RunAsync<AuthService, AuthResponse>(s =>
            s.VerifyAccountAsync(new VerifyOtpRequest { Identifier = "test.fictif@exemple.tn", Code = sent.DevelopmentCode! }));
        Assert.Equal(UserRole.Student, auth.User.Role);

        var login = await _host.RunAsync<AuthService, AuthResponse>(s =>
            s.LoginAsync(new LoginRequest { Identifier = "90000001", Password = "Motdepasse1!" }));
        Assert.Equal("90000001", login.User.Cin);

        // Le code OTP est stocké haché et ne peut pas être réutilisé.
        var stored = await _host.QueryAsync(db => Task.FromResult(db.OtpCodes.ToList()));
        Assert.All(stored, o => Assert.NotEqual(sent.DevelopmentCode, o.CodeHash));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, AuthResponse>(s =>
            s.VerifyAccountAsync(new VerifyOtpRequest { Identifier = "90000001", Code = sent.DevelopmentCode! })));
    }

    [Fact]
    public async Task Duplicate_cin_is_refused()
    {
        await _host.RunAsync<AuthService, OtpSentResponse>(s => s.RegisterAsync(NewStudent()));
        var dup = NewStudent();
        dup.Email = "autre@exemple.tn"; dup.Phone = null;
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, OtpSentResponse>(s => s.RegisterAsync(dup)));
        Assert.Equal("CIN_EXISTANT", ex.Code);
    }

    [Fact]
    public async Task Wrong_password_never_reveals_whether_the_account_exists()
    {
        var unknown = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, AuthResponse>(s =>
            s.LoginAsync(new LoginRequest { Identifier = "inconnu@exemple.tn", Password = "Motdepasse1!" })));
        var wrong = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, AuthResponse>(s =>
            s.LoginAsync(new LoginRequest { Identifier = "superadmin@itbs.tn", Password = "Mauvais1!" })));
        Assert.Equal(unknown.Message, wrong.Message);
    }

    [Fact]
    public async Task Account_is_locked_after_repeated_failures()
    {
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, AuthResponse>(s =>
                s.LoginAsync(new LoginRequest { Identifier = "superadmin@itbs.tn", Password = "Mauvais1!" })));
        var locked = await Assert.ThrowsAsync<BusinessRuleException>(() => _host.RunAsync<AuthService, AuthResponse>(s =>
            s.LoginAsync(new LoginRequest { Identifier = "superadmin@itbs.tn", Password = "SuperAdmin@2026" })));
        Assert.Contains("verrouill", locked.Message, StringComparison.OrdinalIgnoreCase);

        _host.Clock.LocalNow = _host.Clock.LocalNow.AddMinutes(16);
        var ok = await _host.RunAsync<AuthService, AuthResponse>(s =>
            s.LoginAsync(new LoginRequest { Identifier = "superadmin@itbs.tn", Password = "SuperAdmin@2026" }));
        Assert.Equal(UserRole.SuperAdmin, ok.User.Role);
    }
}
