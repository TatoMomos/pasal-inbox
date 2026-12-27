using MediatR;
using Pasal.Api.Accounts;
using Pasal.Application.Catalog;
using Pasal.Domain.Catalog;

namespace Pasal.Api.Catalog;

internal sealed record ProductRequest(string? Name, string? Details, decimal PriceNpr, int Stock, string? Version = null);

internal sealed record FaqRequest(string? Question, string? Answer, string? Version = null);

/// <summary>Everyone who is signed in can read the catalog. Only the owner can change it.</summary>
internal static class CatalogEndpoints
{
    public static void MapCatalog(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/products", (ISender sender, CancellationToken ct) => sender.Send(new GetProductsQuery(), ct));
        app.MapGet("/api/faq", (ISender sender, CancellationToken ct) => sender.Send(new GetFaqQuery(), ct));

        var owner = app.MapGroup("/api").RequireAuthorization(LoginSetup.Owner);

        owner.MapPost("/products", (ProductRequest request, ISender sender, CancellationToken ct) => SaveAsync(null, request, sender, ct));
        owner.MapPut("/products/{id:int}", (int id, ProductRequest request, ISender sender, CancellationToken ct) => SaveAsync(id, request, sender, ct));
        owner.MapDelete("/products/{id:int}", async (int id, ISender sender, CancellationToken ct) =>
            ToResult(await sender.Send(new DeleteProductCommand(id), ct)));

        owner.MapPost("/faq", (FaqRequest request, ISender sender, CancellationToken ct) => SaveAsync(null, request, sender, ct));
        owner.MapPut("/faq/{id:int}", (int id, FaqRequest request, ISender sender, CancellationToken ct) => SaveAsync(id, request, sender, ct));
        owner.MapDelete("/faq/{id:int}", async (int id, ISender sender, CancellationToken ct) =>
            ToResult(await sender.Send(new DeleteFaqCommand(id), ct)));
    }

    private static async Task<IResult> SaveAsync(int? id, ProductRequest request, ISender sender, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        CheckText(errors, "name", request.Name, Product.MaxNameLength);
        CheckText(errors, "details", request.Details, Product.MaxDetailsLength, required: false);
        if (request.PriceNpr is <= 0 or > Product.MaxPrice || decimal.Round(request.PriceNpr, 2) != request.PriceNpr)
        {
            errors["priceNpr"] = [$"The price must be above 0, up to {Product.MaxPrice}, with at most 2 decimals."];
        }

        if (request.Stock is < 0 or > Product.MaxStock)
        {
            errors["stock"] = [$"The stock must be 0 to {Product.MaxStock}."];
        }

        return errors.Count > 0
            ? Results.ValidationProblem(errors)
            : ToResult(await sender.Send(new SaveProductCommand(
                id, request.Version, request.Name!, request.Details ?? "", request.PriceNpr, request.Stock), ct));
    }

    private static async Task<IResult> SaveAsync(int? id, FaqRequest request, ISender sender, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        CheckText(errors, "question", request.Question, FaqEntry.MaxQuestionLength);
        CheckText(errors, "answer", request.Answer, FaqEntry.MaxAnswerLength);
        return errors.Count > 0
            ? Results.ValidationProblem(errors)
            : ToResult(await sender.Send(new SaveFaqCommand(id, request.Version, request.Question!, request.Answer!), ct));
    }

    private static void CheckText(Dictionary<string, string[]> errors, string field, string? value, int max, bool required = true)
    {
        var length = value?.Trim().Length ?? 0;
        if (length > max || (required && length == 0))
        {
            errors[field] = [$"Must be {(required ? 1 : 0)} to {max} characters."];
        }
    }

    private static IResult ToResult(CatalogOutcome outcome) => outcome switch
    {
        CatalogOutcome.Done => Results.NoContent(),
        CatalogOutcome.NotFound => Results.NotFound(),
        CatalogOutcome.Full => Results.Problem("The catalog is full.", statusCode: StatusCodes.Status422UnprocessableEntity),
        _ => Results.Problem("This changed in the meantime.", statusCode: StatusCodes.Status409Conflict),
    };
}
