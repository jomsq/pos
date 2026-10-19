namespace Api;

public sealed class CorsSettings
{
    public const string Section = "Cors";

    public string[] AllowedOrigins { get; set; } = [];
}

public sealed class ClientVersionSettings
{
    public const string Section = "ClientVersion";

    public string Minimum { get; set; } = "1.0.0";
    public string Latest { get; set; } = "1.0.0";
}
