using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Pasal.Application.Catalog;

/// <param name="Version">Sent back with every change, so two people can't overwrite each other.</param>
public sealed record ProductDto(int Id, string Name, string Details, decimal PriceNpr, int Stock, string Version);

public sealed record FaqDto(int Id, string Question, string Answer, string Version);

public sealed record GetProductsQuery : IRequest<IReadOnlyList<ProductDto>>;

public sealed class GetProductsHandler(IPasalDb db) : IRequestHandler<GetProductsQuery, IReadOnlyList<ProductDto>>
{
    public async Task<IReadOnlyList<ProductDto>> Handle(GetProductsQuery request, CancellationToken cancellationToken) =>
        await db.Products.OrderBy(p => p.Name)
            .Select(p => new ProductDto(p.Id, p.Name, p.Details, p.PriceNpr, p.Stock, Convert.ToBase64String(p.Version)))
            .ToListAsync(cancellationToken);
}

public sealed record GetFaqQuery : IRequest<IReadOnlyList<FaqDto>>;

public sealed class GetFaqHandler(IPasalDb db) : IRequestHandler<GetFaqQuery, IReadOnlyList<FaqDto>>
{
    public async Task<IReadOnlyList<FaqDto>> Handle(GetFaqQuery request, CancellationToken cancellationToken) =>
        await db.FaqEntries.OrderBy(f => f.Id)
            .Select(f => new FaqDto(f.Id, f.Question, f.Answer, Convert.ToBase64String(f.Version)))
            .ToListAsync(cancellationToken);
}
