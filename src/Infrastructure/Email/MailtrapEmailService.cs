using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Infrastructure.Email;

/// <summary>Mailtrap Email API settings. Development sends to a Sandbox inbox; production sends live. Config only.</summary>
public sealed class MailtrapOptions
{
    public const string Section = "Mailtrap";

    /// <summary>API token (secret: .env / user-secrets). Empty means email is skipped and logged.</summary>
    public string ApiToken { get; set; } = "";

    public string FromEmail { get; set; } = "";
    public string FromName { get; set; } = "";

    /// <summary>True delivers to the Sandbox inbox <see cref="InboxId"/> so no real email goes out.</summary>
    public bool UseSandbox { get; set; }

    /// <summary>Numeric Sandbox inbox id (Mailtrap › Sandboxes › inbox › Integration).</summary>
    public string? InboxId { get; set; }

    public string SendingApiUrl { get; set; } = "https://send.api.mailtrap.io/";
    public string SandboxApiUrl { get; set; } = "https://sandbox.api.mailtrap.io/";
}

public sealed class EmailSendException(string message) : Exception(message);

/// <summary>
/// Sends through the Mailtrap Email API (transactional stream, or Sandbox when configured).
/// Uses the documented HTTP API directly: the "Mailtrap" id on nuget.org is a third-party SMTP sandbox helper, not the official SDK.
/// </summary>
public sealed class MailtrapEmailService(HttpClient http, IOptions<MailtrapOptions> options, ILogger<MailtrapEmailService> logger)
    : IEmailService
{
    private const int MaxErrorLength = 300;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ApiToken))
        {
            logger.LogInformation("Mailtrap:ApiToken is not set; skipped {Category} email \"{Subject}\"", message.Category, message.Subject);
            return;
        }

        if (string.IsNullOrWhiteSpace(o.FromEmail))
        {
            logger.LogWarning("Mailtrap:FromEmail is not set; skipped {Category} email \"{Subject}\"", message.Category, message.Subject);
            return;
        }

        Uri url;
        if (o.UseSandbox)
        {
            if (!long.TryParse(o.InboxId, out var inboxId))
            {
                logger.LogWarning("Mailtrap:UseSandbox is on but Mailtrap:InboxId is not a numeric inbox id; skipped {Category} email",
                    message.Category);
                return;
            }

            url = new Uri(new Uri(o.SandboxApiUrl), $"api/send/{inboxId}");
        }
        else
        {
            url = new Uri(new Uri(o.SendingApiUrl), "api/send");
        }

        var payload = new SendRequest(
            new Address(o.FromEmail.Trim(), string.IsNullOrWhiteSpace(o.FromName) ? null : o.FromName.Trim()),
            [new Address(message.ToEmail, message.ToName)],
            message.Subject,
            message.TextBody,
            message.HtmlBody,
            message.Category);

        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload, options: Json) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiToken);

        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new EmailSendException($"Mailtrap rejected the {message.Category} email ({(int)response.StatusCode}): {await ReadErrorAsync(response, ct)}");
        }

        logger.LogInformation("Sent {Category} email \"{Subject}\" via Mailtrap{Mode}", message.Category, message.Subject,
            o.UseSandbox ? " Sandbox" : "");
    }

    /// <summary>Mailtrap's error list ({"errors": [...]}), shortened; never the request body or token.</summary>
    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ErrorResponse>(Json, ct);
            var text = body?.Errors is { Count: > 0 } errors ? string.Join("; ", errors) : response.ReasonPhrase ?? "";
            return text.Length > MaxErrorLength ? text[..MaxErrorLength] : text;
        }
        catch (JsonException)
        {
            return response.ReasonPhrase ?? "";
        }
    }

    private sealed record Address(string Email, string? Name);

    private sealed record SendRequest(Address From, IReadOnlyList<Address> To, string Subject, string Text, string Html, string Category);

    private sealed record ErrorResponse(IReadOnlyList<string>? Errors);
}
