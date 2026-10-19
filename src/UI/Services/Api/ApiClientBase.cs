using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace UI.Services.Api;

/// <summary>Shared HTTP plumbing for the typed clients. Pages never see HttpClient.</summary>
public abstract class ApiClientBase(HttpClient http, ApiHealth health)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected HttpClient Http { get; } = http;

    protected Task<ApiResult<T>> GetAsync<T>(string url, CancellationToken ct) =>
        SendAsync<T>(() => new HttpRequestMessage(HttpMethod.Get, url), ct);

    protected Task<ApiResult<T>> PostAsync<T>(string url, object? body, CancellationToken ct) =>
        SendAsync<T>(() => WithBody(HttpMethod.Post, url, body), ct);

    protected Task<ApiResult<T>> PutAsync<T>(string url, object? body, CancellationToken ct) =>
        SendAsync<T>(() => WithBody(HttpMethod.Put, url, body), ct);

    protected async Task<ApiResult> SendNoContentAsync(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        var result = await SendAsync<object>(() => WithBody(method, url, body), ct, expectBody: false);
        return new ApiResult(result.Status == ApiStatus.Ok ? ApiStatus.Ok : result.Status, result.Problem, result.HttpStatus);
    }

    /// <summary>GET a file (CSV export, template). The name comes from Content-Disposition, else <paramref name="fallbackName"/>.</summary>
    protected Task<ApiResult<FileDownload>> GetFileAsync(string url, string fallbackName, CancellationToken ct) =>
        SendAsync<FileDownload>(() => new HttpRequestMessage(HttpMethod.Get, url), ct, async (response, token) =>
        {
            var bytes = await response.Content.ReadAsByteArrayAsync(token);
            var headers = response.Content.Headers;
            var name = FileNameOf(headers.ContentDisposition) ?? fallbackName;
            return (FileDownload?)new FileDownload(name, headers.ContentType?.MediaType ?? "application/octet-stream", bytes);
        });

    /// <summary>POST one file as multipart/form-data (field <paramref name="field"/>) and read a JSON response.</summary>
    protected Task<ApiResult<T>> PostFileAsync<T>(string url, string field, FileUpload file, CancellationToken ct) =>
        SendAsync<T>(() =>
        {
            var content = new MultipartFormDataContent();
            var part = new ByteArrayContent(file.Bytes);
            part.Headers.ContentType = MediaTypeHeaderValue.Parse(string.IsNullOrWhiteSpace(file.ContentType) ? "text/csv" : file.ContentType);
            content.Add(part, field, file.FileName);
            return new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        }, ct);

    private static string? FileNameOf(ContentDispositionHeaderValue? disposition)
    {
        var name = disposition?.FileNameStar ?? disposition?.FileName;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        // Never let a header pick a folder: keep only the file name.
        name = name.Trim().Trim('"');
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        return name.Length == 0 ? null : name;
    }

    private static HttpRequestMessage WithBody(HttpMethod method, string url, object? body)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        return request;
    }

    private Task<ApiResult<T>> SendAsync<T>(Func<HttpRequestMessage> create, CancellationToken ct, bool expectBody = true) =>
        SendAsync(create, ct, (response, token) => response.Content.ReadFromJsonAsync<T>(Json, token), expectBody);

    private async Task<ApiResult<T>> SendAsync<T>(
        Func<HttpRequestMessage> create,
        CancellationToken ct,
        Func<HttpResponseMessage, CancellationToken, Task<T?>> read,
        bool expectBody = true)
    {
        try
        {
            using var request = create();
            using var response = await Http.SendAsync(request, ct);
            health.ReportReachable();

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return ApiResult<T>.Fail(expectBody ? ApiStatus.NoContent : ApiStatus.Ok, http: response.StatusCode);
            }

            if (response.IsSuccessStatusCode)
            {
                if (!expectBody)
                {
                    return new ApiResult<T>(ApiStatus.Ok, default, Problem.Empty, response.StatusCode);
                }

                var value = await read(response, ct);
                return value is null
                    ? ApiResult<T>.Fail(ApiStatus.NoContent, http: response.StatusCode)
                    : new ApiResult<T>(ApiStatus.Ok, value, Problem.Empty, response.StatusCode);
            }

            var problem = await ReadProblemAsync(response, ct);
            var status = response.StatusCode switch
            {
                HttpStatusCode.BadRequest => ApiStatus.Invalid,
                HttpStatusCode.Unauthorized => ApiStatus.Unauthorized,
                HttpStatusCode.Forbidden => ApiStatus.Forbidden,
                HttpStatusCode.NotFound => ApiStatus.NotFound,
                HttpStatusCode.Conflict => ApiStatus.Conflict,
                HttpStatusCode.Locked => ApiStatus.Locked,
                HttpStatusCode.UnprocessableEntity => ApiStatus.Invalid,
                _ => ApiStatus.Error,
            };
            return ApiResult<T>.Fail(status, problem, response.StatusCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return ApiResult<T>.Fail(ApiStatus.Cancelled);
        }
        catch (HttpRequestException)
        {
            health.ReportUnreachable();
            return ApiResult<T>.Fail(ApiStatus.Offline);
        }
        catch (TaskCanceledException)
        {
            // HttpClient timeout
            health.ReportUnreachable();
            return ApiResult<T>.Fail(ApiStatus.Offline);
        }
        catch (JsonException)
        {
            return ApiResult<T>.Fail(ApiStatus.Error);
        }
        catch (NotSupportedException)
        {
            return ApiResult<T>.Fail(ApiStatus.Error);
        }
    }

    private static async Task<Problem> ReadProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(text))
            {
                return Problem.Empty;
            }

            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Problem.Empty;
            }

            var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in errs.EnumerateObject())
                {
                    var messages = field.Value.ValueKind == JsonValueKind.Array
                        ? field.Value.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.String).Select(m => m.GetString()!).ToArray()
                        : field.Value.ValueKind == JsonValueKind.String ? [field.Value.GetString()!] : [];
                    errors[NormalizeField(field.Name)] = messages;
                }
            }

            return new Problem(
                root.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String ? title.GetString() : null,
                root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String ? detail.GetString() : null,
                errors);
        }
        catch (JsonException)
        {
            return Problem.Empty;
        }
    }

    /// <summary>"$.name", "Name" and "Tiers[0].Price" become "name" and "tiers[0].price".</summary>
    private static string NormalizeField(string name)
    {
        var trimmed = name.StartsWith("$.", StringComparison.Ordinal) ? name[2..] : name;
        return string.Join('.', trimmed.Split('.').Select(p => p.Length > 0 ? char.ToLowerInvariant(p[0]) + p[1..] : p));
    }
}

/// <summary>A downloaded file, e.g. a CSV export.</summary>
public sealed record FileDownload(string FileName, string ContentType, byte[] Bytes);

/// <summary>A file picked by the user, sent as multipart/form-data.</summary>
public sealed record FileUpload(string FileName, string ContentType, byte[] Bytes);
