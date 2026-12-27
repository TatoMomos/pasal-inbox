using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Pasal.Api.Demo;
using Pasal.Infrastructure.Accounts;
using Pasal.Infrastructure.Persistence;

namespace Pasal.Api.Accounts;

internal static class LoginSetup
{
    public const string Owner = "Owner";
    public const string Visitor = "Visitor";
    public const string DemoStartLimit = "demo-start";
    public const string SignInLimit = "sign-in";
    public const int SignInsPerMinute = 10;
    public const int MaxPasswordLength = 200;

    public static void AddLogin(this WebApplicationBuilder builder, bool allowVisitors)
    {
        var services = builder.Services;
        services.AddDataProtection().SetApplicationName("Pasal").PersistKeysToDbContext<PasalDbContext>();

        services.AddIdentityCore<Agent>(o =>
            {
                o.User.RequireUniqueEmail = true;
                // Length matters more than a mix of characters.
                o.Password.RequiredLength = 12;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddEntityFrameworkStores<PasalDbContext>()
            .AddClaimsPrincipalFactory<AgentClaims>()
            .AddSignInManager();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = "pasal";
            o.Cookie.HttpOnly = true;
            // Other sites can't make requests as the agent, so no separate CSRF token is needed.
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromDays(7);
            // The Angular app shows the login page, so the API only answers with a status.
            o.Events.OnRedirectToLogin = context => Answer(context.Response, StatusCodes.Status401Unauthorized);
            // Visitors have no account to check against. Turning the demo off signs them out.
            o.Events.OnValidatePrincipal = context =>
            {
                if (CurrentVisitor.IdOf(context.Principal) is null)
                {
                    return SecurityStampValidator.ValidatePrincipalAsync(context);
                }

                if (!allowVisitors)
                {
                    context.RejectPrincipal();
                }

                return Task.CompletedTask;
            };
            o.Events.OnRedirectToAccessDenied = context => Answer(context.Response, StatusCodes.Status403Forbidden);
        });
        // How soon a changed password, role or removed account affects open sessions.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        // Everything needs a login unless it says otherwise, so a new endpoint can't be left open by mistake.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Owner, p => p.RequireRole(Owner))
            .AddPolicy(Visitor, p => p.RequireClaim(CurrentVisitor.ClaimType));

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(SignInLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                CurrentVisitor.AddressOf(context) ?? "",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = SignInsPerMinute, Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(DemoStartLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                CurrentVisitor.AddressOf(context) ?? "",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(10) }));
            // Agents are trusted; visitors could be anyone's script.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, Guid>(context =>
                CurrentVisitor.IdOf(context.User) is { } visitor
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        visitor, _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) })
                    : RateLimitPartition.GetNoLimiter(Guid.Empty));
        });

        // This would load the login keys before the site starts, holding it up while the database wakes. They also load on
        // first use. It comes last because authentication registers it too.
        services.Remove(services.Single(d => d.ImplementationType?.Name == "DataProtectionHostedService"));
    }

    private static Task Answer(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }
}

/// <summary>Puts the owner role in the login cookie.</summary>
internal sealed class AgentClaims(UserManager<Agent> agents, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<Agent>(agents, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(Agent user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (user.IsOwner)
        {
            identity.AddClaim(new Claim(identity.RoleClaimType, LoginSetup.Owner));
        }

        return identity;
    }
}
