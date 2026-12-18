namespace EtsyMarketPlace.Application.Features.Listings.Queries.GetTaxonomyProperties;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization;
using MediatR;

public sealed record GetTaxonomyPropertiesQuery(long TaxonomyId, string? ShopId = null)
    : IRequest<ServiceResponse>;

public sealed class GetTaxonomyPropertiesQueryHandler
    : IRequestHandler<GetTaxonomyPropertiesQuery, ServiceResponse>
{
    private static readonly ConcurrentDictionary<long, (DateTimeOffset ExpiresAt, IReadOnlyList<EtsyTaxonomyPropertyDto> Items)> Cache = new();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);

    private readonly IEtsyListingApiClient _apiClient;

    public GetTaxonomyPropertiesQueryHandler(IEtsyListingApiClient apiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
    }

    public async Task<ServiceResponse> Handle(
        GetTaxonomyPropertiesQuery request,
        CancellationToken cancellationToken)
    {
        if (request.TaxonomyId <= 0)
        {
            return ServiceResponse.CreateError(
                "Geçerli bir Etsy kategori kimliği (taxonomyId) gereklidir.",
                HttpStatusCode.BadRequest);
        }

        if (Cache.TryGetValue(request.TaxonomyId, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
        {
            return ServiceResponse.CreateSuccess("Kategori özellikleri getirildi.", cached.Items);
        }

        try
        {
            var raw = await _apiClient.GetTaxonomyPropertiesAsync(request.TaxonomyId, request.ShopId, cancellationToken);
            var filtered = (raw ?? Array.Empty<EtsyTaxonomyPropertyDto>())
                .Where(p => p.SupportsAttributes && p.PossibleValues is { Count: > 0 })
                .OrderByDescending(p => p.IsRequired)
                .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (filtered.Count > 0)
            {
                Cache[request.TaxonomyId] = (DateTimeOffset.UtcNow.Add(CacheTtl), filtered);
            }

            return ServiceResponse.CreateSuccess("Kategori özellikleri getirildi.", filtered);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError(
                $"Etsy kategori özellikleri çekilemedi: {ex.Message}",
                HttpStatusCode.BadGateway);
        }
    }
}
