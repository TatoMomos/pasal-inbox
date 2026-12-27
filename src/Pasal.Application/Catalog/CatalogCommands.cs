using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Domain.Catalog;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Catalog;

public enum CatalogOutcome
{
    Done,
    NotFound,

    /// <summary>Someone else changed it first.</summary>
    Conflict,

    /// <summary>The catalog is at its limit.</summary>
    Full,
}

public static class CatalogLimits
{
    // Every AI reply and order reading includes the whole catalog, so its size is also a cost.
    public const int Products = 200;
    public const int FaqEntries = 50;
}

/// <param name="Id">Null adds a new product.</param>
public sealed record SaveProductCommand(int? Id, string? Version, string Name, string Details, decimal PriceNpr, int Stock)
    : IRequest<CatalogOutcome>;

public sealed class SaveProductHandler(IPasalDb db) : IRequestHandler<SaveProductCommand, CatalogOutcome>
{
    public async Task<CatalogOutcome> Handle(SaveProductCommand request, CancellationToken cancellationToken)
    {
        if (request.Id is null)
        {
            if (await db.Products.CountAsync(cancellationToken) >= CatalogLimits.Products)
            {
                return CatalogOutcome.Full;
            }

            db.Products.Add(Product.Create(request.Name, request.Details, request.PriceNpr, request.Stock));
            return await db.SaveCatalogAsync(cancellationToken);
        }

        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (product is null)
        {
            return CatalogOutcome.NotFound;
        }

        if (Convert.ToBase64String(product.Version) != request.Version)
        {
            return CatalogOutcome.Conflict;
        }

        product.Edit(request.Name, request.Details, request.PriceNpr, request.Stock);
        return await db.SaveCatalogAsync(cancellationToken);
    }
}

public sealed record DeleteProductCommand(int Id) : IRequest<CatalogOutcome>;

public sealed class DeleteProductHandler(IPasalDb db) : IRequestHandler<DeleteProductCommand, CatalogOutcome>
{
    public async Task<CatalogOutcome> Handle(DeleteProductCommand request, CancellationToken cancellationToken)
    {
        if (await db.Products.FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken) is not { } product)
        {
            return CatalogOutcome.NotFound;
        }

        db.Products.Remove(product);
        return await db.SaveCatalogAsync(cancellationToken);
    }
}

/// <param name="Id">Null adds a new entry.</param>
public sealed record SaveFaqCommand(int? Id, string? Version, string Question, string Answer) : IRequest<CatalogOutcome>;

public sealed class SaveFaqHandler(IPasalDb db) : IRequestHandler<SaveFaqCommand, CatalogOutcome>
{
    public async Task<CatalogOutcome> Handle(SaveFaqCommand request, CancellationToken cancellationToken)
    {
        if (request.Id is null)
        {
            if (await db.FaqEntries.CountAsync(cancellationToken) >= CatalogLimits.FaqEntries)
            {
                return CatalogOutcome.Full;
            }

            db.FaqEntries.Add(FaqEntry.Create(request.Question, request.Answer));
            return await db.SaveCatalogAsync(cancellationToken);
        }

        var entry = await db.FaqEntries.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (entry is null)
        {
            return CatalogOutcome.NotFound;
        }

        if (Convert.ToBase64String(entry.Version) != request.Version)
        {
            return CatalogOutcome.Conflict;
        }

        entry.Edit(request.Question, request.Answer);
        return await db.SaveCatalogAsync(cancellationToken);
    }
}

public sealed record DeleteFaqCommand(int Id) : IRequest<CatalogOutcome>;

public sealed class DeleteFaqHandler(IPasalDb db) : IRequestHandler<DeleteFaqCommand, CatalogOutcome>
{
    public async Task<CatalogOutcome> Handle(DeleteFaqCommand request, CancellationToken cancellationToken)
    {
        if (await db.FaqEntries.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken) is not { } entry)
        {
            return CatalogOutcome.NotFound;
        }

        db.FaqEntries.Remove(entry);
        return await db.SaveCatalogAsync(cancellationToken);
    }
}

internal static class CatalogUpdates
{
    public static async Task<CatalogOutcome> SaveCatalogAsync(this IPasalDb db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CatalogOutcome.Conflict;
        }

        // Drafts nobody has used yet may quote the old price or policy. They're written again when needed.
        await db.Suggestions.Where(s => s.Status == SuggestionStatus.Proposed).ExecuteDeleteAsync(cancellationToken);
        return CatalogOutcome.Done;
    }
}
