using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ITBS.Desktop.Services;

/// <summary>Erreur renvoyée par l'API (message français prêt à afficher).</summary>
public class ApiException : Exception
{
    public HttpStatusCode? Status { get; }
    public string? Code { get; }
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public ApiException(string message, HttpStatusCode? status = null, string? code = null,
        IReadOnlyDictionary<string, string[]>? errors = null, Exception? inner = null) : base(message, inner)
    {
        Status = status;
        Code = code;
        Errors = errors ?? new Dictionary<string, string[]>();
    }

    /// <summary>Message complet : message principal + détails de validation.</summary>
    public string FullMessage
    {
        get
        {
            var details = Errors.SelectMany(e => e.Value).Distinct().ToList();
            if (details.Count == 0) return Message;
            if (details.Count == 1 && details[0] == Message) return Message;
            return Message + Environment.NewLine + string.Join(Environment.NewLine, details.Select(d => "• " + d));
        }
    }
}

public record DownloadedFile(byte[] Content, string ContentType, string FileName);

/// <summary>
/// Accès HTTP à l'API ITBS. Toute la logique métier reste côté serveur : le client n'accède
/// jamais directement à la base de données.
/// </summary>
public sealed class ApiClient
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly SessionState _session;

    public ApiClient(HttpClient http, SessionState session)
    {
        _http = http;
        _session = session;
    }

    public Uri BaseAddress => _http.BaseAddress!;

    public Task<T> GetAsync<T>(string url, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Get, url, null, ct);
    public Task<T> PostAsync<T>(string url, object? body = null, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Post, url, body ?? new { }, ct);
    public Task<T> PutAsync<T>(string url, object body, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Put, url, body, ct);
    public Task<T> PatchAsync<T>(string url, object body, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Patch, url, body, ct);
    public Task PostAsync(string url, object? body = null, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Post, url, body ?? new { }, ct, expectBody: false);
    public Task PatchAsync(string url, object body, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Patch, url, body, ct, expectBody: false);
    public Task DeleteAsync(string url, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Delete, url, null, ct, expectBody: false);
    public Task<T> DeleteAsync<T>(string url, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Delete, url, null, ct);

    /// <summary>Envoi multipart (pièces justificatives).</summary>
    public async Task<T> UploadAsync<T>(string url, IDictionary<string, string> fields, byte[] content, string fileName,
        string contentType, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (key, value) in fields) form.Add(new StringContent(value), key);
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        using var response = await SendRawAsync(request, ct);
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    /// <summary>Téléchargement d'un fichier privé (pièce, attestation, export, calendrier).</summary>
    public async Task<DownloadedFile> DownloadAsync(string url, string fallbackName, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await SendRawAsync(request, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var type = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var name = response.Content.Headers.ContentDisposition?.FileNameStar
                   ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                   ?? fallbackName;
        return new DownloadedFile(bytes, type, name);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct, bool expectBody = true)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        using var response = await SendRawAsync(request, ct);
        if (!expectBody || response.StatusCode == HttpStatusCode.NoContent) return default!;
        var result = await response.Content.ReadFromJsonAsync<T>(Json, ct);
        return result!;
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (_session.Token is { } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(CultureInfo.CurrentUICulture.Name));

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiException($"Impossible de joindre le serveur ITBS ({_http.BaseAddress}). Vérifiez votre connexion et que l'API est démarrée.", inner: ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ApiException("Le serveur ne répond pas (délai dépassé). Réessayez dans quelques instants.", inner: ex);
        }

        if (response.IsSuccessStatusCode) return response;

        var error = await ReadProblemAsync(response, ct);
        response.Dispose();
        if (error.Status == HttpStatusCode.Unauthorized && _session.IsAuthenticated)
            _session.Expire("Votre session a expiré ou a été révoquée. Veuillez vous reconnecter.");
        throw error;
    }

    private static async Task<ApiException> ReadProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var status = response.StatusCode;
        string? title = null, detail = null, code = null;
        var errors = new Dictionary<string, string[]>();
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (!string.IsNullOrWhiteSpace(text) && text.TrimStart().StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.TryGetProperty("title", out var t)) title = t.GetString();
                if (root.TryGetProperty("detail", out var d)) detail = d.GetString();
                if (root.TryGetProperty("code", out var c)) code = c.GetString();
                if (root.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
                    foreach (var p in e.EnumerateObject())
                        errors[p.Name] = p.Value.ValueKind == JsonValueKind.Array
                            ? p.Value.EnumerateArray().Select(x => x.GetString() ?? "").ToArray()
                            : new[] { p.Value.ToString() };
            }
        }
        catch (JsonException)
        {
            // Corps non JSON : on se rabat sur un message générique ci-dessous.
        }

        var message = detail ?? title ?? status switch
        {
            HttpStatusCode.Unauthorized => "Authentification requise.",
            HttpStatusCode.Forbidden => "Vous n'avez pas les droits nécessaires pour cette action.",
            HttpStatusCode.NotFound => "Élément introuvable.",
            HttpStatusCode.TooManyRequests => "Trop de tentatives. Patientez une minute avant de réessayer.",
            >= HttpStatusCode.InternalServerError => "Une erreur interne est survenue sur le serveur. Réessayez plus tard.",
            _ => $"La requête a échoué ({(int)status})."
        };
        if (status == HttpStatusCode.TooManyRequests && detail is null)
            message = "Trop de tentatives. Patientez une minute avant de réessayer.";
        return new ApiException(message, status, code, errors);
    }
}

/// <summary>Construction de chaînes de requête (les énumérations sont envoyées en entier).</summary>
public static class Query
{
    public static string Build(string path, params (string Key, object? Value)[] values)
    {
        var parts = values.Where(v => v.Value is not null && !(v.Value is string s && string.IsNullOrWhiteSpace(s)))
            .Select(v => $"{Uri.EscapeDataString(v.Key)}={Uri.EscapeDataString(Format(v.Value!))}")
            .ToList();
        return parts.Count == 0 ? path : $"{path}?{string.Join("&", parts)}";
    }

    private static string Format(object value) => value switch
    {
        DateTime d => d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        Enum e => Convert.ToInt32(e, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };
}
