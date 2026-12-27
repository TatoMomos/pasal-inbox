using MediatR;
using Pasal.Application.Inbox;
using Pasal.Application.Sales;
using Pasal.Domain.Sales;

namespace Pasal.Api.Sales;

internal sealed record DraftOrderRequest(bool UseAi);

internal sealed record EditOrderRequest(
    string Version, IReadOnlyList<EditedLine> Lines, string? CustomerName, string? Phone, string? Address, decimal DeliveryFee);

internal sealed record OrderActionRequest(string Version, OrderAction Action);

internal sealed record VerifyPaymentRequest(Guid OrderId, IReadOnlyList<PaymentIssue>? AcceptedIssues = null);

internal static class SalesEndpoints
{
    public static void MapSales(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/conversations/{id:guid}/sales", (Guid id, ISender sender, CancellationToken ct) =>
            sender.Send(new GetSalesQuery(id), ct));

        app.MapPost("/api/conversations/{id:guid}/orders/draft", async (Guid id, DraftOrderRequest request, ISender sender, CancellationToken ct) =>
            ToResult(await sender.Send(new DraftOrderCommand(id, request.UseAi), ct)));

        app.MapPut("/api/orders/{id:guid}", async (Guid id, EditOrderRequest request, ISender sender, CancellationToken ct) =>
        {
            var errors = Validate(request);
            return errors.Count > 0
                ? Results.ValidationProblem(errors)
                : ToResult(await sender.Send(new EditOrderCommand(
                    id, request.Version,
                    request.Lines.Select(l => l with { Options = l.Options ?? "" }).ToList(),
                    new DeliveryDetails(request.CustomerName ?? "", request.Phone ?? "", request.Address ?? ""), request.DeliveryFee), ct));
        });

        app.MapPost("/api/orders/{id:guid}/action", async (Guid id, OrderActionRequest request, ISender sender, CancellationToken ct) =>
            ToResult(await sender.Send(new OrderActionCommand(id, request.Version, request.Action), ct)));

        app.MapPost("/api/payments/{id:guid}/verify", async (Guid id, VerifyPaymentRequest request, ISender sender, CancellationToken ct) =>
            ToResult(await sender.Send(new VerifyPaymentCommand(id, request.OrderId, request.AcceptedIssues ?? []), ct)));

        app.MapPost("/api/payments/{id:guid}/reject", async (Guid id, ISender sender, CancellationToken ct) =>
            ToResult(await sender.Send(new RejectPaymentCommand(id), ct)));

        app.MapGet("/api/images/{id:guid}", async (Guid id, HttpResponse response, ISender sender, CancellationToken ct) =>
        {
            if (await sender.Send(new GetImageQuery(id), ct) is not { } image)
            {
                return Results.NotFound();
            }

            // Customers choose these bytes, so the browser must only ever treat them as an image.
            response.Headers.XContentTypeOptions = "nosniff";
            response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            response.Headers.CacheControl = "private, max-age=86400, immutable";
            return Results.Bytes(image.Content, image.ContentType);
        });
    }

    private static Dictionary<string, string[]> Validate(EditOrderRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Lines is null || request.Lines.Count > Order.MaxLines || request.Lines.Any(l => l is null || l.Quantity is < 1 or > Order.MaxQuantity))
        {
            errors["lines"] = [$"Up to {Order.MaxLines} lines, each with a quantity of 1 to {Order.MaxQuantity}."];
        }

        if (request.DeliveryFee is < 0 or > Order.MaxDeliveryFee)
        {
            errors["deliveryFee"] = [$"The delivery fee must be 0 to {Order.MaxDeliveryFee}."];
        }

        if (new[] { request.CustomerName, request.Phone, request.Address }.Any(t => t?.Length > Order.MaxTextLength))
        {
            errors["delivery"] = [$"Details can be up to {Order.MaxTextLength} characters each."];
        }

        return errors;
    }

    private static IResult ToResult(SalesOutcome outcome) => outcome switch
    {
        SalesOutcome.Done => Results.NoContent(),
        SalesOutcome.NotFound => Results.NotFound(),
        SalesOutcome.Invalid => Results.Problem("A product in this order no longer exists.", statusCode: StatusCodes.Status400BadRequest),
        SalesOutcome.AiUnavailable => Results.Problem("The AI couldn't read the order.", statusCode: StatusCodes.Status503ServiceUnavailable),
        SalesOutcome.AiLimitReached => Results.Problem("The AI limit is used up.", statusCode: StatusCodes.Status429TooManyRequests),
        SalesOutcome.NeedsReview => Results.Problem("This payment has issues that need a look first.", statusCode: StatusCodes.Status422UnprocessableEntity),
        _ => Results.Problem("This changed in the meantime.", statusCode: StatusCodes.Status409Conflict),
    };
}
