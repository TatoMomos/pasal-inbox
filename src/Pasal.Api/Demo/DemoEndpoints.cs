using MediatR;
using Pasal.Api.Accounts;
using Pasal.Application.Demo;

namespace Pasal.Api.Demo;

internal sealed record DemoStatus(bool Enabled, bool RealAi);

internal sealed record DemoLineDto(string Text, bool IsReceipt);

internal sealed record DemoCustomerDto(string Name, IEnumerable<DemoLineDto> Lines);

internal sealed record WriteAsCustomerRequest(Guid Id, string? Text, bool SendReceipt = false);

internal static class DemoEndpoints
{
    public static void MapDemo(this IEndpointRouteBuilder app, DemoSettings settings, bool realAi)
    {
        // The login page asks this, to know whether to offer the demo. Without real AI, only the suggested messages get answers.
        app.MapGet("/api/demo", () => new DemoStatus(settings.Enabled, settings.Enabled && realAi)).AllowAnonymous();
        if (!settings.Enabled)
        {
            return;
        }

        app.MapPost("/api/demo/session", async (HttpContext context, ISender sender, CancellationToken ct) =>
        {
            await sender.Send(new StartDemoCommand(await context.SignInVisitorAsync()), ct);
            return new SessionDto("Demo visitor", IsOwner: false, IsDemo: true);
        }).AllowAnonymous().RequireRateLimiting(LoginSetup.DemoStartLimit);

        var visitor = app.MapGroup("/api/demo").RequireAuthorization(LoginSetup.Visitor);

        visitor.MapGet("/script", () => DemoScript.Customers.Select(
            c => new DemoCustomerDto(c.Name, c.Lines.Select(l => new DemoLineDto(l.Text, l.IsReceipt)))));

        visitor.MapPost("/conversations/{id:guid}/messages", async (Guid id, WriteAsCustomerRequest request, ISender sender, CancellationToken ct) =>
        {
            var text = request.SendReceipt ? null : request.Text?.Trim() ?? "";
            if (request.Id == Guid.Empty || text?.Length is 0 or > WriteAsCustomerCommand.MaxLength)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["text"] = [$"An id and 1 to {WriteAsCustomerCommand.MaxLength} characters are required."],
                });
            }

            return await sender.Send(new WriteAsCustomerCommand(id, request.Id, text), ct) switch
            {
                SimulateOutcome.Done => Results.Accepted(),
                SimulateOutcome.LimitReached => Results.Problem(
                    "The limit for your own messages is used up.", statusCode: StatusCodes.Status429TooManyRequests),
                _ => Results.NotFound(),
            };
        });
    }
}
