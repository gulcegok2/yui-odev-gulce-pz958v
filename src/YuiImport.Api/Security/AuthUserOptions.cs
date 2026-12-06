namespace YuiImport.Api.Security;

public sealed class AuthUserOptions
{
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "";
}
