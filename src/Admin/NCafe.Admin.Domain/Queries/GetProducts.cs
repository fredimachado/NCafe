using MediatR;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Admin.Domain.Queries;

public record GetProducts : IRequest<Product[]>;

internal sealed class GetProductsHandler(IReadModelRepository<Product> productRepository) : IRequestHandler<GetProducts, Product[]>
{
    private readonly IReadModelRepository<Product> _productRepository = productRepository;

    public async Task<Product[]> Handle(GetProducts query, CancellationToken cancellation)
    {
        return (await _productRepository.GetAll())
            .Where(p => !p.IsDeleted)
            .ToArray();
    }
}
