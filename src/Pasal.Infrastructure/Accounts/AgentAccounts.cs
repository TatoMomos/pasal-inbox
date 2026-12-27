using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pasal.Infrastructure.Accounts;

public static class AgentAccounts
{
    /// <summary>
    /// Makes the accounts match the settings. There is no sign-up or password screen, so changing a password
    /// or removing someone is done there. Either one also ends that person's open sessions.
    /// </summary>
    /// <returns>How many people can sign in.</returns>
    public static async Task<int> SyncAgentsAsync(this IServiceProvider services, IEnumerable<AgentAccount> accounts)
    {
        await using var scope = services.CreateAsyncScope();
        var agents = scope.ServiceProvider.GetRequiredService<UserManager<Agent>>();
        var kept = new HashSet<Guid>();

        foreach (var account in accounts.Where(a => !string.IsNullOrWhiteSpace(a.Email)))
        {
            var email = account.Email.Trim();
            var agent = await agents.FindByEmailAsync(email);
            if (agent is null)
            {
                agent = new Agent { UserName = email, Email = email, IsOwner = account.IsOwner };
                Require(await agents.CreateAsync(agent, account.Password), email);
            }
            else if (!await agents.CheckPasswordAsync(agent, account.Password))
            {
                Require(await agents.RemovePasswordAsync(agent), email);
                Require(await agents.AddPasswordAsync(agent, account.Password), email);
            }

            if (agent.IsOwner != account.IsOwner)
            {
                agent.IsOwner = account.IsOwner;
                Require(await agents.UpdateAsync(agent), email);
            }

            kept.Add(agent.Id);
        }

        foreach (var agent in await agents.Users.Where(a => !kept.Contains(a.Id)).ToListAsync())
        {
            Require(await agents.DeleteAsync(agent), agent.Email);
        }

        return kept.Count;
    }

    private static void Require(IdentityResult result, string? email)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Login account {email} can't be set up: {string.Join(" ", result.Errors.Select(e => e.Description))}");
        }
    }
}
