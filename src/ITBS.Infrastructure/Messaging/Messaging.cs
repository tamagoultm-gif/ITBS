using System.Net.Http.Json;
using System.Threading.Channels;
using ITBS.Application.Abstractions;
using ITBS.Application.Services;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ITBS.Infrastructure.Messaging;

public class SmtpOptions
{
    public const string Section = "Smtp";
    /// <summary>Vide = mode développement : les e-mails sont écrits en fichiers .eml dans DevOutboxPath.</summary>
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@itbs.tn";
    public string FromName { get; set; } = "ITBS – Scolarité";
    public string DevOutboxPath { get; set; } = "storage/dev-outbox";
}

public class SmsOptions
{
    public const string Section = "Sms";
    /// <summary>
    /// URL d'un fournisseur SMS HTTP (POST JSON { to, message }). Vide = mode développement
    /// (les SMS sont écrits dans DevOutboxPath).
    /// </summary>
    public string? ProviderUrl { get; set; }
    public string? ApiKey { get; set; }
    public string SenderId { get; set; } = "ITBS";
    public string DevOutboxPath { get; set; } = "storage/dev-outbox";
}

/// <summary>Envoi d'e-mails avec MailKit ; en l'absence de serveur SMTP, écriture des messages en .eml (développement).</summary>
public class MailKitEmailSender : IEmailSender
{
    private readonly SmtpOptions _options;
    private readonly ILogger<MailKitEmailSender> _logger;

    public MailKitEmailSender(IOptions<SmtpOptions> options, ILogger<MailKitEmailSender> logger)
    {
        _options = options.Value; _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.Host);

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_options.FromName, _options.FromAddress));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        if (!IsConfigured)
        {
            Directory.CreateDirectory(_options.DevOutboxPath);
            var file = Path.Combine(_options.DevOutboxPath, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.eml");
            await message.WriteToAsync(file, ct);
            _logger.LogInformation("Mode développement : e-mail « {Subject} » enregistré dans {File}", subject, Path.GetFileName(file));
            return;
        }

        using var client = new SmtpClient();
        await client.ConnectAsync(_options.Host, _options.Port, _options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto, ct);
        if (!string.IsNullOrEmpty(_options.UserName))
            await client.AuthenticateAsync(_options.UserName, _options.Password ?? "", ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
        _logger.LogInformation("E-mail « {Subject} » envoyé", subject);
    }
}

public class HttpSmsSender : ISmsSender
{
    private readonly SmsOptions _options;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<HttpSmsSender> _logger;

    public HttpSmsSender(IOptions<SmsOptions> options, IHttpClientFactory http, ILogger<HttpSmsSender> logger)
    {
        _options = options.Value; _http = http; _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ProviderUrl);

    public async Task SendAsync(string phone, string message, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            Directory.CreateDirectory(_options.DevOutboxPath);
            var file = Path.Combine(_options.DevOutboxPath, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-sms.txt");
            await File.WriteAllTextAsync(file, $"À : {phone}\nDe : {_options.SenderId}\n\n{message}\n", ct);
            _logger.LogInformation("Mode développement : SMS enregistré dans {File}", Path.GetFileName(file));
            return;
        }
        var client = _http.CreateClient("sms");
        using var request = new HttpRequestMessage(HttpMethod.Post, _options.ProviderUrl)
        {
            Content = JsonContent.Create(new { to = phone, from = _options.SenderId, message })
        };
        if (!string.IsNullOrEmpty(_options.ApiKey)) request.Headers.Add("Authorization", $"Bearer {_options.ApiKey}");
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        _logger.LogInformation("SMS envoyé via le fournisseur configuré");
    }
}

/// <summary>File d'attente en mémoire des e-mails de notification.</summary>
public class EmailQueue : IEmailQueue
{
    private readonly Channel<EmailMessage> _channel = Channel.CreateUnbounded<EmailMessage>();
    public ChannelReader<EmailMessage> Reader => _channel.Reader;
    public void Enqueue(EmailMessage message) => _channel.Writer.TryWrite(message);
}

/// <summary>Envoie en arrière-plan les e-mails de notification, avec 3 tentatives. Les échecs sont journalisés.</summary>
public class EmailBackgroundService : BackgroundService
{
    private readonly EmailQueue _queue;
    private readonly IServiceProvider _services;
    private readonly ILogger<EmailBackgroundService> _logger;

    public EmailBackgroundService(EmailQueue queue, IServiceProvider services, ILogger<EmailBackgroundService> logger)
    {
        _queue = queue; _services = services; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var scope = _services.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(message.To, message.Subject, message.HtmlBody, stoppingToken);
                    break;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Échec d'envoi de l'e-mail « {Subject} » (tentative {Attempt}/3)", message.Subject, attempt);
                    if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(5 * attempt), stoppingToken);
                }
            }
        }
    }
}
