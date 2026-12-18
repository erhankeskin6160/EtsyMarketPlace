namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Orders;
using EtsyMarketPlace.Application.Shipping;
using Xunit;

public sealed class ArasGlobalPricingParityTests
{
    private sealed class DummyLogisticsClient : IEtsyLogisticsApiClient
    {
        public Task<IReadOnlyList<EtsyFulfillmentReceipt>> GetFulfillmentReceiptsAsync(string shopId, int lookbackDays = 45, bool? wasShipped = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<EtsyFulfillmentReceipt>>(Array.Empty<EtsyFulfillmentReceipt>());
        public Task<EtsyFulfillmentReceipt?> GetFulfillmentReceiptByIdAsync(string shopId, long receiptId, CancellationToken cancellationToken = default)
            => Task.FromResult<EtsyFulfillmentReceipt?>(null);
        public Task<bool> SubmitTrackingAsync(string shopId, long receiptId, string trackingCode, string carrierName, bool sendBcc = false, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public Task<string> GetRawShippingProfilesJsonAsync(string shopId, CancellationToken cancellationToken = default)
            => Task.FromResult("{}");
        public Task<string?> GetRawReadinessDefinitionsJsonAsync(string shopId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>("{}");
        public Task<string?> GetRawActiveListingsJsonAsync(string shopId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>("{}");
        public Task<string?> GetRawSellerTaxonomyNodesJsonAsync(string shopId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>("{}");
    }

    [Fact]
    public void GenerateFallbackOffers_At3DesiUS_MatchesLiveArasPanelBasePrices()
    {
        var offers = ArasGlobalPricingService.GenerateFallbackOffers(3.0, "US");

        var widect = Assert.Single(offers, o => o.Cargo == "Widect");
        var fedex = Assert.Single(offers, o => o.Cargo == "FedEx");
        var ups = Assert.Single(offers, o => o.Cargo == "UPS");

        Assert.Equal(23.70m, widect.Price);
        Assert.Equal(29.44m, fedex.Price);
        Assert.Equal(33.51m, ups.Price);
    }

    [Fact]
    public async Task GetCarrierQuotesAsync_ArasWidectUS_IncludesFullDdpAndPeakSurcharges()
    {
        var orchestrator = new ShipmentOrchestratorService(
            new ShipmentCreationManager(),
            new DummyLogisticsClient());

        var result = await orchestrator.GetCarrierQuotesAsync(new CarrierQuotesQuery
        {
            WeightKg = 2.0,
            WidthCm = 25,
            LengthCm = 30,
            HeightCm = 20, // 25*30*20 / 5000 = 3.00 desi
            CountryCode = "US",
            DeclaredValueUsd = 11.00m,
            Quantity = 1,
            HsCode = "3926400000",
            UsdTryRate = 50.77m
        });

        var arasWidect = result.Quotes.FirstOrDefault(q => q.CarrierKey == "aras" && q.SubCarrier == "Widect");
        Assert.NotNull(arasWidect);
        Assert.Equal(23.70m, arasWidect!.PriceUsd);
        Assert.Equal(2.75m, arasWidect.CarrierProcessingFeeUsd); // $1.50 DDP + $1.00 Peak + $0.25 Service
        Assert.True(arasWidect.GrandTotalUsd >= 28.40m && arasWidect.GrandTotalUsd <= 28.45m,
            $"Expected Aras Widect DDP total ~$28.42, got {arasWidect.GrandTotalUsd}");
    }
}
