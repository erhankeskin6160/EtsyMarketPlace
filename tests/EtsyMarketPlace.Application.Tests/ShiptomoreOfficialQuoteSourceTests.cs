namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// Resmî fiyat kaynağının istek şekli ve teklif eşleştirmesi.
/// Anahtar yokken boş liste döndüğü (uydurma fiyat üretilmediği) de doğrulanır.
/// </summary>
public sealed class ShiptomoreOfficialQuoteSourceTests
{
    private sealed class StubApi : IShiptomoreOfficialApi
    {
        public bool HasCredentials { get; set; } = true;
        public string BaseUrl { get; set; } = "https://api.test";
        public ShiptomorePriceRequest? LastPriceRequest;
        public List<ShiptomorePriceOption> Options { get; set; } = new();
        public List<ShiptomoreHsCode> HsCodes { get; set; } = new();

        public Task<IReadOnlyList<string>> GetProvidersAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        public Task<IReadOnlyList<ShiptomoreHsCode>> SearchHsCodesAsync(string query, int limit = 50, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ShiptomoreHsCode>>(HsCodes);

        public Task<IReadOnlyList<ShiptomorePriceOption>> CalculatePricesAsync(ShiptomorePriceRequest request, CancellationToken ct = default)
        {
            LastPriceRequest = request;
            return Task.FromResult<IReadOnlyList<ShiptomorePriceOption>>(Options);
        }

        public Task<ShiptomoreShipmentResponse> CreateShipmentAsync(ShiptomoreShipmentRequest request, CancellationToken ct = default)
            => Task.FromResult(new ShiptomoreShipmentResponse());

        public Task<ShiptomoreShipmentDetail> GetShipmentAsync(string slug, bool includeLabels = false, CancellationToken ct = default)
            => Task.FromResult(new ShiptomoreShipmentDetail());

        public Task<byte[]> DownloadLabelAsync(string slug, string labelFormat = "a4", CancellationToken ct = default)
            => Task.FromResult(Array.Empty<byte>());

        public Task CancelShipmentAsync(string slug, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static ShiptomoreQuoteRequest Request() => new()
    {
        ToCountry = "de",
        WeightKg = 0.4,
        HeightCm = 10,
        WidthCm = 15,
        LengthCm = 20,
        Quantity = 1
    };

    [Fact]
    public void BuildPriceRequest_NormalisesCountryAndSendsParcel()
    {
        var built = ShiptomoreOfficialQuoteSource.BuildPriceRequest(Request());

        Assert.Equal("DE", built.CountryCode);
        Assert.Equal("custom", built.PackageType);
        Assert.Equal("DDP", built.IncotermCode);
        var parcel = Assert.Single(built.Parcels!);
        Assert.Equal(0.4, parcel.Weight, 3);
        Assert.Equal(20, parcel.Length, 3);
        Assert.Equal(1, parcel.Qty);
    }

    [Fact]
    public void BuildPriceRequest_FallsBackToSaneDefaultsForEmptyDimensions()
    {
        var built = ShiptomoreOfficialQuoteSource.BuildPriceRequest(new ShiptomoreQuoteRequest { ToCountry = "US" });

        var parcel = Assert.Single(built.Parcels!);
        Assert.Equal(0.4, parcel.Weight, 3);
        Assert.Equal(20, parcel.Length, 3);
        Assert.Equal(15, parcel.Width, 3);
        Assert.Equal(10, parcel.Height, 3);
    }

    [Fact]
    public async Task GetQuotes_UsesOfficialSlugsAndMarksThemAsLive()
    {
        var api = new StubApi
        {
            Options =
            {
                new ShiptomorePriceOption { ProviderSlug = "ups", ServiceSlug = "ups_express_3day", Price = 12.85m, Currency = "USD", BillingWeight = 0.6 }
            }
        };
        var source = new ShiptomoreOfficialQuoteSource(api);

        var offers = await source.GetQuotesAsync(Request());

        var offer = Assert.Single(offers);
        Assert.Equal("ups", offer.Carrier);
        Assert.Equal("ups_express_3day", offer.ServiceName);
        Assert.Equal(12.85m, offer.Price);
        Assert.Equal(0.6, offer.BillableWeight, 3);
        Assert.Contains("canlı", offer.Note);
        Assert.NotNull(api.LastPriceRequest);
    }

    [Fact]
    public async Task GetQuotes_ReturnsNothingWhenCredentialsAreMissing()
    {
        var api = new StubApi { HasCredentials = false };
        var source = new ShiptomoreOfficialQuoteSource(api);

        Assert.False(source.IsAvailable);
        var offers = await source.GetQuotesAsync(Request());

        Assert.Empty(offers);
        Assert.Null(api.LastPriceRequest); // API'ye hiç gidilmedi
    }

    [Fact]
    public async Task GetQuotes_SkipsOptionsWithoutSlugs()
    {
        var api = new StubApi
        {
            Options =
            {
                new ShiptomorePriceOption { ProviderSlug = "", ServiceSlug = "x", Price = 1m },
                new ShiptomorePriceOption { ProviderSlug = "dhl", ServiceSlug = "", Price = 2m },
                new ShiptomorePriceOption { ProviderSlug = "ups", ServiceSlug = "ground", Price = 3m }
            }
        };
        var source = new ShiptomoreOfficialQuoteSource(api);

        var offers = await source.GetQuotesAsync(Request());

        var offer = Assert.Single(offers);
        Assert.Equal("ups", offer.Carrier);
    }

    [Theory]
    [InlineData(true, "custom", "DDP")]
    [InlineData(false, "custom", "DAP")]
    [InlineData(true, "document", null)]
    public void BuildPriceRequest_SetsIncotermCodeByIsDdpAndPackageType(
        bool isDdp,
        string packageType,
        string? expectedIncoterm)
    {
        var req = Request();
        req.IsDdp = isDdp;
        req.PackageType = packageType;

        var built = ShiptomoreOfficialQuoteSource.BuildPriceRequest(req);

        Assert.Equal(packageType, built.PackageType);
        Assert.Equal(expectedIncoterm, built.IncotermCode);
        if (packageType == "document")
        {
            Assert.Null(built.ProductLines);
            Assert.Null(built.ProductCurrency);
        }
        else
        {
            Assert.NotNull(built.ProductLines);
            Assert.Single(built.ProductLines!);
            Assert.Equal("USD", built.ProductCurrency);
        }
    }

    [Fact]
    public void BuildPriceRequest_PopulatesProductLinesAndIossForCustomsTariffCalculation()
    {
        var req = Request();
        req.HsCode = "39264000";
        req.ProductDescription = "Captain Jack Sparrow Resin Statue";
        req.ProductQuantity = 2;
        req.UnitDeclaredValueUsd = 15.50m;
        req.IossNumber = "IM3720000224";

        var built = ShiptomoreOfficialQuoteSource.BuildPriceRequest(req);

        Assert.Equal("sale", built.ShipmentType);
        Assert.Equal("DDP", built.IncotermCode);
        Assert.Equal("USD", built.ProductCurrency);
        Assert.Equal("IM3720000224", built.CollectIdNumber);
        var line = Assert.Single(built.ProductLines!);
        Assert.Equal("Captain Jack Sparrow Resin Statue", line.Description);
        Assert.Equal(2, line.Qty);
        Assert.Equal(15.50m, line.UnitPrice);
        Assert.Equal("TR", line.OriginCountryCode);
        Assert.Equal("39264000", line.HsCode);
    }

    [Fact]
    public async Task GetQuotes_Resolves10DigitHsCodeViaApiBeforePriceCalculation()
    {
        var api = new StubApi
        {
            HsCodes =
            {
                new ShiptomoreHsCode { Code = "39264000", Description = "Plastic figurines" }
            },
            Options =
            {
                new ShiptomorePriceOption { ProviderSlug = "fedex", ServiceSlug = "fedex_express_3day", Price = 15.73m, Currency = "USD", BillingWeight = 0.6 }
            }
        };
        var source = new ShiptomoreOfficialQuoteSource(api);
        var req = Request();
        req.HsCode = "3926400000";
        req.ProductQuantity = 1;
        req.UnitDeclaredValueUsd = 1.00m;

        var offers = await source.GetQuotesAsync(req);

        Assert.Single(offers);
        Assert.NotNull(api.LastPriceRequest);
        var line = Assert.Single(api.LastPriceRequest!.ProductLines!);
        Assert.Equal("39264000", line.HsCode);
        Assert.Equal(1.00m, line.UnitPrice);
    }

    [Fact]
    public void MapToOffer_UsesOfficialPricingBreakdownWhenPresent()
    {
        var option = new ShiptomorePriceOption
        {
            ProviderSlug = "widect",
            ServiceSlug = "widect_standard",
            Price = 18.31m,
            Currency = "USD",
            BillingWeight = 1.0,
            Pricing = new ShiptomorePricing
            {
                Currency = "USD",
                FreightPrice = 17.86m,
                Charges = new List<ShiptomoreCharge>
                {
                    new() { Type = "additional_cost", Name = "DDP", Price = 0.45m }
                },
                Discount = 0m,
                TotalPrice = 18.31m
            }
        };

        var offer = ShiptomoreOfficialQuoteSource.MapToOffer(option);

        Assert.True(offer.HasOfficialPricingBreakdown);
        Assert.Equal(17.86m, offer.Price);
        Assert.Equal(18.31m, offer.TotalPrice);
        Assert.Equal(0.45m, offer.DdpFeeUsd);
        Assert.Equal("DDP", offer.DdpFeeName);
    }
}
