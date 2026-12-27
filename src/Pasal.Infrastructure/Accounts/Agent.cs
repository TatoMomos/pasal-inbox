using Microsoft.AspNetCore.Identity;

namespace Pasal.Infrastructure.Accounts;

/// <summary>Someone who works in the shop's inbox.</summary>
public sealed class Agent : IdentityUser<Guid>;

/// <summary>An account from the settings (Login:Accounts).</summary>
public sealed class AgentAccount
{
    public string Email { get; init; } = "";
    public string Password { get; init; } = "";
}
