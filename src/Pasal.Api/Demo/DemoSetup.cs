using System.Net.Sockets;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Pasal.Application.Ai;
using Pasal.Application.Demo;

namespace Pasal.Api.Demo;

internal sealed class CurrentVisitor(IHttpContextAccessor accessor) : ICurrentVisitor
{
    public const string ClaimType = "visitor";

    public Guid? Id => IdOf(accessor.HttpContext?.User);

    public string? Address => AddressOf(accessor.HttpContext);

    /// <summary>One IPv6 customer gets a whole /64 network, so that counts as one address.</summary>
    public static string? AddressOf(HttpContext? context)
    {
        var address = context?.Connection.RemoteIpAddress;
        if (address is null || address.AddressFamily != AddressFamily.InterNetworkV6 || address.IsIPv4MappedToIPv6)
        {
            return address?.MapToIPv4().ToString();
        }

        return Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8));
    }

    public static Guid? IdOf(ClaimsPrincipal? user) => Guid.TryParse(user?.FindFirstValue(ClaimType), out var id) ? id : null;
}

internal static class DemoSetup
{
    private static readonly TimeSpan VisitLength = TimeSpan.FromDays(1);

    /// <summary>Puts the saved answers and the budget in front of the AI. Call it after the AI is registered.</summary>
    public static void AddDemoAssistant(this IServiceCollection services)
    {
        var ai = services.Last(d => d.ServiceType == typeof(IAiAssistant));
        services.Remove(ai);
        services.AddSingleton<IAiAssistant>(sp => new DemoAssistant(
            (IAiAssistant)ActivatorUtilities.CreateInstance(sp, ai.ImplementationType!),
            sp.GetRequiredService<IAiBudget>(), sp.GetRequiredService<VisitorLimits>(), sp.GetRequiredService<ICurrentVisitor>()));
    }

    /// <summary>Signs in a new visitor. They have no account: the cookie is all there is.</summary>
    public static async Task<Guid> SignInVisitorAsync(this HttpContext context)
    {
        var id = Guid.NewGuid();
        var identity = new ClaimsIdentity(
            [new Claim(CurrentVisitor.ClaimType, id.ToString()), new Claim(ClaimTypes.Email, "Demo visitor")],
            IdentityConstants.ApplicationScheme);
        await context.SignInAsync(IdentityConstants.ApplicationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow + VisitLength });
        return id;
    }
}
