namespace Api.Auth;

public static class PosClaims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";
    public const string TerminalId = "terminal_id";
}

public static class Policies
{
    public const string Owner = "Owner";
    public const string ManagerOrOwner = "ManagerOrOwner";
}
