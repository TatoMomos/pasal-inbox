using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Pasal.Api.Demo;
using Pasal.Infrastructure.Accounts;

namespace Pasal.Api.Accounts;

internal sealed record SignInRequest(string? Email, string? Password);

internal sealed record SessionDto(string Email, bool IsOwner, bool IsDemo = false);

internal static class SessionEndpoints
{
    private const string Route = "/api/session";

    public static void MapSession(this IEndpointRouteBuilder app)
    {
        app.MapGet(Route, (ClaimsPrincipal agent) => new SessionDto(agent.FindFirstValue(ClaimTypes.Email) ?? "", agent.IsInRole(LoginSetup.Owner), CurrentVisitor.IdOf(agent) is not null)).WithName("GetSession");
        app.MapPost(Route, SignInAsync).AllowAnonymous().RequireRateLimiting(LoginSetup.SignInLimit).WithName("SignIn");
        app.MapDelete(Route, async (SignInManager<Agent> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).AllowAnonymous().WithName("SignOut");
    }

    /// <summary>A wrong password, an unknown email and a paused account all get the same answer.</summary>
    private static async Task<IResult> SignInAsync(
        SignInRequest request, SignInManager<Agent> signIn, IPasswordHasher<Agent> hasher)
    {
        var email = request.Email?.Trim() ?? "";
        var password = request.Password ?? "";
        if (email.Length is 0 or > 256 || password.Length is 0 or > LoginSetup.MaxPasswordLength)
        {
            return Refuse();
        }

        if (await signIn.UserManager.FindByEmailAsync(email) is not { } agent)
        {
            // Takes as long as checking a real password, so timing doesn't show which emails have an account.
            hasher.HashPassword(new Agent(), password);
            return Refuse();
        }

        var result = await signIn.PasswordSignInAsync(agent, password, isPersistent: true, lockoutOnFailure: true);
        return result.Succeeded ? Results.Ok(new SessionDto(agent.Email!, agent.IsOwner)) : Refuse();
    }

    private static IResult Refuse() => Results.Problem("Wrong email or password.", statusCode: StatusCodes.Status401Unauthorized);
}
