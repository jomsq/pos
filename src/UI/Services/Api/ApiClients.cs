namespace UI.Services.Api;

/// <summary>Named HttpClient registrations.</summary>
public static class ApiClients
{
    /// <summary>With the Bearer token and refresh-on-401.</summary>
    public const string Default = "pos-api";

    /// <summary>Without the auth handler; used for the refresh call itself.</summary>
    public const string Anonymous = "pos-api-anonymous";
}
