namespace EtsyMarketPlace.Application.Tests.ListingOptimization;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Features.Listings.Commands.RollbackListingSnapshot;
using EtsyMarketPlace.Application.Features.Listings.Commands.UpdateListing;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using Xunit;

public sealed class PreFlightListingGateServiceTests
{
    private sealed class InMemorySnapshotRepo : IListingRevisionSnapshotRepository
    {
        private long _nextId = 1;
        public List<ListingRevisionSnapshotDto> Items { get; } = [];

        public Task<ListingRevisionSnapshotDto> SaveSnapshotAsync(SaveListingRevisionSnapshotRequest request, CancellationToken cancellationToken = default)
        {
            var dto = new ListingRevisionSnapshotDto(
                _nextId++,
                request.ShopId,
                request.ListingId,
                request.Source,
                request.Title,
                request.Description,
                request.Tags,
                request.Materials,
                request.PriceUsd,
                request.Quantity,
                DateTimeOffset.UtcNow);
            Items.Add(dto);
            return Task.FromResult(dto);
        }

        public Task<IReadOnlyList<ListingRevisionSnapshotDto>> GetRecentAsync(string shopId, long listingId, int limit = 20, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ListingRevisionSnapshotDto> list = Items
                .Where(x => x.ShopId == shopId && x.ListingId == listingId)
                .OrderByDescending(x => x.CreatedAtUtc)
                .Take(limit)
                .ToList();
            return Task.FromResult(list);
        }

        public Task<ListingRevisionSnapshotDto?> GetByIdAsync(string shopId, long snapshotId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(x => x.ShopId == shopId && x.Id == snapshotId));
    }

    private sealed class FakeListingService : IEtsyListingService
    {
        public UpdateListingRequestDto? LastUpdatedDto { get; private set; }
        public string? LastListingId { get; private set; }

        public Task<IReadOnlyList<ShopListingItemDto>> GetShopListingsAsync(string shopId, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ShopListingItemDto>>([]);

        public Task<ListingUpdateResultDto> UpdateListingAsync(string shopId, string listingId, UpdateListingRequestDto request, CancellationToken cancellationToken = default)
        {
            LastListingId = listingId;
            LastUpdatedDto = request;
            return Task.FromResult(new ListingUpdateResultDto(true, listingId, "OK"));
        }

        public Task<ListingUpdateResultDto> UpdateListingStateAsync(string shopId, long listingId, string state, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ListingUpdateResultDto(true, listingId.ToString(), "OK"));

        public Task<IReadOnlyList<EtsyMarketPlace.Application.EtsyIntegration.SavedListingAuditRecord>> GetListingAuditsAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyMarketPlace.Application.EtsyIntegration.SavedListingAuditRecord>>([]);
    }

    [Fact]
    public void Evaluate_BlocksHardTrademarkAndAllowsWithExplicitOverride()
    {
        var gate = new PreFlightListingGateService();

        var blocked = gate.Evaluate(new PreFlightListingInput(
            Title: "3D Printed Disney Mickey Mouse Desk Lamp",
            Description: "Handmade decorative lamp.",
            Tags: ["desk lamp", "3d printed"]));

        Assert.Equal(PreFlightDecision.Block, blocked.Decision);
        Assert.False(blocked.CanProceed);
        Assert.True(blocked.RequiresOverride);
        Assert.NotEmpty(blocked.BlockReasons);

        var overridden = gate.Evaluate(new PreFlightListingInput(
            Title: "3D Printed Disney Mickey Mouse Desk Lamp",
            Description: "Handmade decorative lamp.",
            Tags: ["desk lamp", "3d printed"],
            AcknowledgeRiskOverride: true));

        Assert.Equal(PreFlightDecision.Block, overridden.Decision);
        Assert.True(overridden.CanProceed);
        Assert.False(overridden.RequiresOverride);
    }

    [Fact]
    public void Evaluate_FlagsWorstCaseMarginLossUnderOffsiteAdsAndSuggestsBreakEvenPrice()
    {
        var gate = new PreFlightListingGateService();

        var result = gate.Evaluate(new PreFlightListingInput(
            Title: "Handmade Minimalist Oak Desk Organizer Stand",
            Description: "Solid oak modular desk stand for studio organization.",
            Tags: ["desk organizer", "wood desk stand", "office storage"],
            PriceUsd: 30m,
            ProductCostUsd: 12m,
            ShippingCostUsd: 14m,
            DiscountPercent: 10m,
            SellerCountry: "TR"));

        Assert.Equal(PreFlightDecision.Review, result.Decision);
        Assert.True(result.CanProceed);
        Assert.NotNull(result.Margin);
        Assert.True(result.Margin!.HasCostData);
        Assert.False(result.Margin.IsWorstCaseProfitable);
        Assert.True(result.Margin.WorstCaseNetProfitUsd < 0m);
        Assert.True(result.Margin.MinimumBreakEvenPriceUsd > 30m);
    }

    [Fact]
    public async Task UpdateListingAndRollback_SavesSnapshotBlocksTrademarkAndRestoresPreviousVersion()
    {
        var gate = new PreFlightListingGateService();
        var snapshots = new InMemorySnapshotRepo();
        var listingService = new FakeListingService();
        var updateHandler = new UpdateListingCommandHandler(listingService, gate, snapshots);

        var blockedResp = await updateHandler.Handle(new UpdateListingCommandRequest
        {
            ShopId = "53236321",
            ListingId = "12345678",
            Dto = new UpdateListingRequestDto("53236321", "Marvel Avengers Desk Lamp", "Cool lamp", ["lamp"], ["PLA"])
        }, CancellationToken.None);

        Assert.False(blockedResp.Success);
        Assert.Equal((int)HttpStatusCode.UnprocessableEntity, blockedResp.StatusCode);
        Assert.Null(listingService.LastUpdatedDto);

        var okResp = await updateHandler.Handle(new UpdateListingCommandRequest
        {
            ShopId = "53236321",
            ListingId = "12345678",
            Dto = new UpdateListingRequestDto("53236321", "Minimalist Modular Wall Organizer", "Clean modular wall shelf.", ["wall shelf"], ["PLA"])
        }, CancellationToken.None);

        Assert.True(okResp.Success);
        Assert.Single(snapshots.Items);
        var savedSnapId = snapshots.Items[0].Id;

        var rollbackHandler = new RollbackListingSnapshotCommandHandler(snapshots, listingService);
        var rollbackResp = await rollbackHandler.Handle(new RollbackListingSnapshotCommand
        {
            ShopId = "53236321",
            ListingId = 12345678,
            SnapshotId = savedSnapId
        }, CancellationToken.None);

        Assert.True(rollbackResp.Success);
        Assert.Equal("Minimalist Modular Wall Organizer", listingService.LastUpdatedDto?.Title);
    }
}
