namespace EtsyMarketPlace.Application.Tests;

using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// ShipEntegra sipariş ve etiket isteklerinin panel sözleşmesine uyduğunu doğrular.
/// Şema, panelin gerçek ağ trafiğinden (28-29.09 gece yakalaması) alınmıştır.
/// </summary>
public sealed class ShipEntegraCreateOrderPayloadTests
{
    [Fact]
    public void CreateOrderPayload_MatchesPanelContract()
    {
        var request = new ShipEntegraCreateOrderRequest
        {
            ShipTo = new ShipEntegraShipTo
            {
                Name = "Inge Neuer",
                Address1 = "Conrad-Scholl-Str 2",
                City = "Koblenz",
                ZipCode = "56068",
                Country = "DE"
            },
            Currency = "USD",
            Reference = "4176634453",
            Description = "3D Printed Gothic Gargoyle Mini Figure",
            Products =
            {
                new ShipEntegraOrderProduct { Name = "Figur", Quantity = 1, UnitPrice = 11m, HsCode = "0302530000" }
            },
            Packages =
            {
                new ShipEntegraOrderPackage { PackageQuantity = 1, Weight = 0.4, Width = 15, Length = 20, Height = 10 }
            }
        };

        string json = JsonSerializer.Serialize(request);

        Assert.Contains("\"shipTo\":", json);
        Assert.Contains("\"zipCode\":\"56068\"", json);
        Assert.Contains("\"country\":\"DE\"", json);
        Assert.Contains("\"products\":[", json);
        Assert.Contains("\"hsCode\":\"0302530000\"", json);
        Assert.Contains("\"packages\":[", json);
        Assert.Contains("\"packageQuantity\":1", json);
        Assert.Contains("\"reference\":\"4176634453\"", json);
        // shippingType panel gibi boş bırakıldı: alan istekte yer almaz (canlı doğrulama 29.09.2026).
        Assert.DoesNotContain("\"shippingType\"", json);

        // Boş bırakılan opsiyonel alanlar istekte yer almaz.
        Assert.DoesNotContain("\"state\"", json);
        Assert.DoesNotContain("\"email\"", json);
        Assert.DoesNotContain("\"address2\"", json);
    }

    [Fact]
    public void CreateOrderPayload_IncludesStateAndEmail_WhenProvided()
    {
        var request = new ShipEntegraCreateOrderRequest
        {
            ShipTo = new ShipEntegraShipTo
            {
                Name = "John Doe",
                Address1 = "742 Evergreen Terrace",
                City = "Springfield",
                State = "OR",
                ZipCode = "97477",
                Country = "US",
                Email = "customer@example.com"
            },
            Currency = "USD",
            Reference = "1",
            ShippingType = 1,
            Description = "Item",
            Products = { new ShipEntegraOrderProduct { Name = "Item", Quantity = 1, UnitPrice = 5m, HsCode = "0302530000" } },
            Packages = { new ShipEntegraOrderPackage { PackageQuantity = 1, Weight = 1, Width = 11, Length = 11, Height = 11 } }
        };

        string json = JsonSerializer.Serialize(request);

        Assert.Contains("\"state\":\"OR\"", json);
        // ABD için DDP (1) — ShipEntegraShippingTypeResolver ile eşleşir (canlıda doğrulandı).
        Assert.Contains("\"shippingType\":1", json);
        Assert.Contains("\"email\":\"customer@example.com\"", json);
    }

    [Fact]
    public void CreateLabelPayload_MatchesPanelContract()
    {
        var request = new ShipEntegraCreateLabelRequest
        {
            SpecialService = "shipentegra-express",
            Content = "Figur",
            Weight = 0.4,
            Currency = "USD",
            Items =
            {
                new ShipEntegraLabelItem
                {
                    ItemId = 761193992,
                    DeclaredPrice = 11m,
                    DeclaredQuantity = 1,
                    OrderId = 592003769,
                    Gtip = "0302530000"
                }
            },
            OrderId = 592003769,
            ServiceType = 1,
            Country = "DE"
        };

        string json = JsonSerializer.Serialize(request);

        Assert.Contains("\"specialService\":\"shipentegra-express\"", json);
        Assert.Contains("\"itemId\":761193992", json);
        Assert.Contains("\"orderId\":592003769", json);
        Assert.Contains("\"gtip\":\"0302530000\"", json);
        Assert.Contains("\"verpackg\":-1", json);
        Assert.Contains("\"errorMessage\":{}", json);
        Assert.Contains("\"insurance\":false", json);
        Assert.Contains("\"noTracking\":false", json);
        Assert.DoesNotContain("\"manufacturerPid\"", json);
    }

    [Fact]
    public void CreateOrderAndLabelPayloads_SerializeEuPidFields_WhenPopulated()
    {
        var orderRequest = new ShipEntegraCreateOrderRequest
        {
            ShipTo = new ShipEntegraShipTo
            {
                Name = "Giulia Impellizzeri",
                Address1 = "Viale Tirreno 10",
                City = "Catania",
                State = "CT",
                ZipCode = "95123",
                Country = "IT"
            },
            Currency = "USD",
            Reference = "4279827950",
            ShippingType = 3,
            IossNumber = "IM3720000224",
            Description = "Cloud Strife Figurine",
            Products =
            {
                new ShipEntegraOrderProduct
                {
                    Name = "Cloud Strife Figurine",
                    Quantity = 1,
                    UnitPrice = 24m,
                    HsCode = "3926400000",
                    Sku = "ETSY-4279827950-1",
                    MerchantPid = "ETSY-4279827950-1",
                    ManufacturerPid = "MP-4279827950-1",
                    StandardizedPid = "Y081"
                }
            },
            Packages = { new ShipEntegraOrderPackage { PackageQuantity = 1, Weight = 0.4, Width = 15, Length = 20, Height = 10 } }
        };

        string orderJson = JsonSerializer.Serialize(orderRequest);
        Assert.Contains("\"sku\":\"ETSY-4279827950-1\"", orderJson);
        Assert.Contains("\"merchantPid\":\"ETSY-4279827950-1\"", orderJson);
        Assert.Contains("\"manufacturerPid\":\"MP-4279827950-1\"", orderJson);
        Assert.Contains("\"standardizedPid\":\"Y081\"", orderJson);
        Assert.Contains("\"vatNumber\":\"IM3720000224\"", orderJson);
        Assert.DoesNotContain("\"iossNumber\"", orderJson);
        Assert.Contains("\"shippingType\":3", orderJson);

        var labelRequest = new ShipEntegraCreateLabelRequest
        {
            SpecialService = "shipentegra-worldwide-standard",
            Content = "Cloud Strife Figurine",
            Weight = 0.4,
            IossNumber = "IM3720000224",
            Currency = "USD",
            OrderId = 592003769,
            ServiceType = 1,
            Country = "IT",
            Items =
            {
                new ShipEntegraLabelItem
                {
                    ItemId = 761193992,
                    DeclaredPrice = 24m,
                    DeclaredQuantity = 1,
                    OrderId = 592003769,
                    Gtip = "3926400000",
                    MerchantPid = "ETSY-4279827950-1",
                    ManufacturerPid = "MP-4279827950-1",
                    StandardizedPid = "Y081"
                }
            }
        };

        string labelJson = JsonSerializer.Serialize(labelRequest);
        Assert.Contains("\"merchantPid\":\"ETSY-4279827950-1\"", labelJson);
        Assert.Contains("\"manufacturerPid\":\"MP-4279827950-1\"", labelJson);
        Assert.Contains("\"standardizedPid\":\"Y081\"", labelJson);
    }

    [Theory]
    [InlineData(
        "Captain Jack Sparrow Resin Statue | Pirates of the Caribbean Figure | 3D Printed Collectible Model | Hand Painted Movie Decor Gift",
        "Captain Jack Sparrow Resin Statue Pirates of the")]
    [InlineData("Gift | Hand-Painted (Limited) ✨ & Rare / Model", "Gift Hand-Painted Limited Rare Model")]
    [InlineData("3D Printed Gothic Gargoyle Mini Figure", "3D Printed Gothic Gargoyle Mini Figure")]
    [InlineData("12345678901234567890123456789012345678901234567890", "12345678901234567890123456789012345678901234567890")]
    [InlineData("||| /// &&&", "Etsy Order Item")]
    [InlineData("   ", "Etsy Order Item")]
    [InlineData(null, "Etsy Order Item")]
    public void NormalizeOrderDescription_Enforces50CharShipEntegraLimit(string? input, string expected)
    {
        string normalized = ShipEntegraShipmentCreationProvider.NormalizeOrderDescription(input);

        Assert.Equal(expected, normalized);
        Assert.True(normalized.Length <= ShipEntegraShipmentCreationProvider.MaxOrderDescriptionLength);
        Assert.False(string.IsNullOrWhiteSpace(normalized));
        Assert.DoesNotContain("|", normalized);
    }

    [Fact]
    public void NormalizeOrderDescription_TruncatesLongSpacelessTitleAtExactly50Chars()
    {
        string raw = new string('A', 80);
        string normalized = ShipEntegraShipmentCreationProvider.NormalizeOrderDescription(raw);

        Assert.Equal(50, normalized.Length);
    }

    [Fact]
    public async Task CreateShipmentAsync_TruncatesLongEtsyTitleTo50Chars_ForOrderAndLabelRequests()
    {
        var stubClient = new CapturingShipEntegraApiClient();
        var provider = new ShipEntegraShipmentCreationProvider(
            apiClient: stubClient,
            settingsProvider: () => new ShipEntegraSettings
            {
                BearerToken = "Bearer " + JwtTokenInspector.CreateSyntheticToken()
            });

        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4290487311,
                BuyerName = "PatrickLeifeld",
                StreetAddress = "Saarbrücker Straße 73-75",
                City = "Essen",
                PostalCode = "45138",
                CountryCode = "DE",
                IossNumber = "IM3720000224",
                Currency = "USD",
                TotalPrice = 145m,
                Items =
                {
                    new()
                    {
                        ListingId = 4432074656,
                        Title = "Captain Jack Sparrow Resin Statue | Pirates of the Caribbean Figure | 3D Printed Collectible Model | Hand Painted Movie Decor Gift",
                        Quantity = 1,
                        Price = 145m,
                        HsCode = "3926400000"
                    }
                }
            },
            WeightKg = 0.5,
            WidthCm = 20,
            LengthCm = 26,
            HeightCm = 15,
            HsCode = "3926400000",
            SelectedServiceCode = "shipentegra-worldwide-standard",
            SelectedSubCarrier = "ShipEntegra",
            IsDdp = true
        };

        var result = await provider.CreateShipmentAsync(context);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.NotNull(stubClient.CapturedOrderRequest);
        Assert.NotNull(stubClient.CapturedLabelRequest);
        Assert.True(stubClient.CapturedOrderRequest!.Description.Length <= 50);
        Assert.True(stubClient.CapturedLabelRequest!.Content.Length <= 50);
        Assert.DoesNotContain("|", stubClient.CapturedOrderRequest.Description);
        Assert.DoesNotContain("|", stubClient.CapturedLabelRequest.Content);
        Assert.DoesNotContain("|", stubClient.CapturedOrderRequest.Products[0].Name);
        Assert.Equal("Patrick Leifeld", stubClient.CapturedOrderRequest.ShipTo.Name);
        Assert.Equal("IM3720000224", stubClient.CapturedOrderRequest.IossNumber);
        Assert.Equal("IM3720000224", stubClient.CapturedLabelRequest.IossNumber);
        Assert.Equal(1, stubClient.CapturedLabelRequest.Verpackg); // DE -> 1 (Ambalaj yasasını biliyorum)
        Assert.Equal(2, stubClient.CapturedLabelRequest.ServiceType); // worldwide-standard -> 2 (Eco)
        Assert.Equal(stubClient.CapturedOrderRequest.Description, stubClient.CapturedLabelRequest.Content);
    }

    [Fact]
    public async Task CreateShipmentAsync_WhenLabelApiRejects_ReturnsFailureWithRealErrorMessage()
    {
        var stubClient = new CapturingShipEntegraApiClient
        {
            LabelException = new ShipEntegraBusinessException("ERR.24010.9999", "VerpackG veya IOSS hatası", 400)
        };
        var provider = new ShipEntegraShipmentCreationProvider(
            apiClient: stubClient,
            settingsProvider: () => new ShipEntegraSettings
            {
                BearerToken = "Bearer " + JwtTokenInspector.CreateSyntheticToken()
            });

        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4290487312,
                BuyerName = "Patrick Leifeld",
                StreetAddress = "Saarbrücker Straße 73-75",
                City = "Essen",
                PostalCode = "45138",
                CountryCode = "DE",
                IossNumber = "IM3720000224",
                Currency = "USD",
                TotalPrice = 145m
            },
            WeightKg = 0.4,
            WidthCm = 15,
            LengthCm = 20,
            HeightCm = 10,
            HsCode = "3926400000",
            SelectedServiceCode = "shipentegra-worldwide-standard",
            ServiceType = "ShipEntegra Worldwide Standard — ECO",
            DeclaredValueUsd = 1.00m,
            DeclaredQuantity = 1
        };

        var result = await provider.CreateShipmentAsync(context);

        Assert.False(result.IsSuccess);
        Assert.Contains("987654321", result.ErrorMessage);
        Assert.Contains("ERR.24010.9999", result.ErrorMessage);
        Assert.NotNull(stubClient.CapturedOrderRequest);
        Assert.Equal(1.00m, stubClient.CapturedOrderRequest!.Products[0].UnitPrice);
    }

    [Theory]
    [InlineData("PatrickLeifeld", "Patrick Leifeld")]
    [InlineData("Patrick Leifeld", "Patrick Leifeld")]
    [InlineData("patrick_leifeld", "patrick leifeld")]
    [InlineData("patrick.leifeld", "patrick leifeld")]
    [InlineData("Patrick", "Patrick Buyer")]
    [InlineData("-", "Etsy Buyer")]
    [InlineData("   ", "Etsy Buyer")]
    [InlineData(null, "Etsy Buyer")]
    public void NormalizeRecipientName_EnsuresFirstAndLastNameForShipEntegra(string? input, string expected)
    {
        string normalized = ShipEntegraShipmentCreationProvider.NormalizeRecipientName(input);

        Assert.Equal(expected, normalized);
        Assert.Contains(" ", normalized);
    }

    private sealed class CapturingShipEntegraApiClient : IShipEntegraApiClient
    {
        public ShipEntegraCreateOrderRequest? CapturedOrderRequest { get; private set; }
        public ShipEntegraCreateLabelRequest? CapturedLabelRequest { get; private set; }
        public System.Exception? LabelException { get; set; }

        public Task<ShipEntegraAuthTokens?> LoginAsync(string email, string password, CancellationToken cancellationToken = default) =>
            Task.FromResult<ShipEntegraAuthTokens?>(null);

        public Task<ShipEntegraAuthTokens?> AuthenticateWithClientCredentialsAsync(string clientId, string clientSecret, CancellationToken cancellationToken = default) =>
            Task.FromResult<ShipEntegraAuthTokens?>(null);

        public Task<List<ShipEntegraQuoteOffer>> FetchLiveQuotesAsync(ShipEntegraQuoteRequest request, string rawBearerToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<ShipEntegraQuoteOffer>());

        public Task<ShipEntegraTariffResponse> CalculateTariffByCarrierAsync(ShipEntegraTariffRequest request, string rawBearerToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShipEntegraTariffResponse());

        public Task<ShipEntegraOrderResult> CreateOrderAsync(ShipEntegraCreateOrderRequest request, string rawBearerToken, CancellationToken cancellationToken = default)
        {
            CapturedOrderRequest = request;
            return Task.FromResult(new ShipEntegraOrderResult
            {
                OrderId = 987654321,
                ItemIds = new List<long> { 11223344 }
            });
        }

        public Task<List<long>> GetOrderItemsAsync(long orderId, string rawBearerToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<long> { 11223344 });

        public Task<byte[]?> CreateLabelAsync(ShipEntegraCreateLabelRequest request, string rawBearerToken, CancellationToken cancellationToken = default)
        {
            CapturedLabelRequest = request;
            if (LabelException != null)
            {
                return Task.FromException<byte[]?>(LabelException);
            }
            return Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes("%PDF-1.4\n"));
        }

        public Task<byte[]?> DownloadLabelFileAsync(string url, CancellationToken cancellationToken = default) =>
            Task.FromResult<byte[]?>(null);
    }
}
