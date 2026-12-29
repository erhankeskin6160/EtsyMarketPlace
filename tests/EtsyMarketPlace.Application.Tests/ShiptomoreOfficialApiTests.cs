namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Infrastructure.Shipping;

/// <summary>
/// Ship to More resmî API istemcisinin sözleşmeye uyduğunu doğrular:
/// alan adları, "sale" gönderim tipi, IOSS'un doğru alana yazılması, Basic auth
/// ve 422 hata gövdesinin okunabilir mesaja çevrilmesi.
/// Ağa çıkılmaz; sahte mesaj işleyici kullanılır.
/// </summary>
public sealed class ShiptomoreOfficialApiTests
{
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Code, string Body)> _responses = new();

        public List<string> RequestBodies { get; } = new();
        public List<HttpRequestMessage> Requests { get; } = new();

        public ScriptedHandler(params (HttpStatusCode Code, string Body)[] responses)
        {
            foreach (var r in responses)
            {
                _responses.Enqueue(r);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            RequestBodies.Add(request.Content == null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken));

            var (code, body) = _responses.Count > 0 ? _responses.Dequeue() : (HttpStatusCode.OK, "{}");
            return new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static (ShiptomoreOfficialApiClient Client, ScriptedHandler Handler) Build(
        params (HttpStatusCode Code, string Body)[] responses)
    {
        var handler = new ScriptedHandler(responses);
        var settings = new ShiptomoreSettings
        {
            ClientId = "client-id",
            ClientSecret = "s3cr3t"
        };

        var client = new ShiptomoreOfficialApiClient(new HttpClient(handler), () => settings)
        {
            BaseUrl = "https://api.test"
        };

        return (client, handler);
    }

    private static ShiptomoreShipmentRequest SampleShipment() => new()
    {
        ProviderSlug = "ups",
        ServiceSlug = "ups_express_3day",
        ReceiverCountryCode = "DE",
        ReceiverName = "Inge Neuer",
        ReceiverPhone = "+4900000",
        ReceiverEmail = "inge@example.de",
        ReceiverStreet = "Conrad-Scholl-Str 2",
        ReceiverCity = "Koblenz",
        ReceiverZip = "56068",
        CollectIdNumber = "IM3720000224",
        CustomerReference = "#4176634453",
        IncludeLabels = true,
        LabelFormat = "thermal",
        Parcels = { new ShiptomoreParcel { Weight = 0.6, Height = 10, Width = 15, Length = 20 } },
        ProductLines = { new ShiptomoreProductLine { Description = "3D Figur", Qty = 1, UnitPrice = 11m, HsCode = "3926400000" } }
    };

    [Fact]
    public async Task PriceRequest_UsesSpecFieldNames_AndMapsOptions()
    {
        var (client, handler) = Build((HttpStatusCode.OK,
            """{"data":[{"provider_slug":"ups","service_slug":"ups_express_3day","price":12.85,"currency":"USD","billing_weight":0.6,"pricing":{"currency":"USD","freight_price":11.40,"charges":[{"type":"additional_cost","name":"DDP","price":1.45}],"discount":0,"total_price":12.85}}]}"""));

        var options = await client.CalculatePricesAsync(new ShiptomorePriceRequest
        {
            CountryCode = "DE",
            CollectIdNumber = "IM3720000224",
            Parcels = new List<ShiptomoreParcelDimensions>
            {
                new ShiptomoreParcelDimensions { Weight = 0.4, Height = 10, Width = 15, Length = 20 }
            },
            ProductLines = new List<ShiptomoreProductLine>
            {
                new ShiptomoreProductLine { Description = "3D Figur", Qty = 1, UnitPrice = 11m, OriginCountryCode = "TR", HsCode = "39264000", Sku = "ETSY-123", ManufacturerCode = "MP-123" }
            }
        });

        string body = handler.RequestBodies[0];
        Assert.Contains("\"country_code\":\"DE\"", body);
        Assert.Contains("\"package_type\":\"custom\"", body);
        Assert.Contains("\"shipment_type\":\"sale\"", body);
        Assert.Contains("\"incoterm_code\":\"DDP\"", body);
        Assert.Contains("\"product_currency\":\"USD\"", body);
        Assert.Contains("\"collect_id_number\":\"IM3720000224\"", body);
        Assert.Contains("\"parcels\":[", body);
        Assert.Contains("\"product_lines\":[", body);
        Assert.Contains("\"hs_code\":\"39264000\"", body);
        Assert.Contains("\"sku\":\"ETSY-123\"", body);
        Assert.Contains("\"manufacturer_code\":\"MP-123\"", body);
        Assert.Contains("\"weight\":0.4", body);
        Assert.Contains("\"qty\":1", body);

        var option = Assert.Single(options);
        Assert.Equal("ups", option.ProviderSlug);
        Assert.Equal("ups_express_3day", option.ServiceSlug);
        Assert.Equal(12.85m, option.Price);
        Assert.Equal(0.6, option.BillingWeight, 3);
        Assert.NotNull(option.Pricing);
        Assert.Equal(11.40m, option.Pricing!.FreightPrice);
        Assert.Equal(12.85m, option.Pricing.TotalPrice);
        var charge = Assert.Single(option.Pricing.Charges);
        Assert.Equal("DDP", charge.Name);
        Assert.Equal(1.45m, charge.Price);
    }

    [Fact]
    public async Task ShipmentRequest_SendsSaleTypeAndIossCollectId()
    {
        var (client, handler) = Build((HttpStatusCode.Created,
            """{"id":"abc123","odoo_name":"S0001","state":"confirmed","tracking_numbers":["TRK1"]}"""));

        var result = await client.CreateShipmentAsync(SampleShipment());

        string body = handler.RequestBodies[0];
        Assert.Contains("\"shipment_type\":\"sale\"", body);
        Assert.Contains("\"collect_id_number\":\"IM3720000224\"", body);
        Assert.Contains("\"collect_id_type\":\"ioss\"", body);
        Assert.Contains("\"customer_reference\":\"#4176634453\"", body);
        Assert.Contains("\"include_labels\":true", body);
        Assert.Contains("\"label_format\":\"thermal\"", body);
        Assert.Contains("\"hs_code\":\"3926400000\"", body);

        Assert.Equal("abc123", result.Id);
        Assert.Single(result.TrackingNumbers);
    }

    [Fact]
    public async Task Auth_UsesBasicWithClientIdAndSecret()
    {
        var (client, handler) = Build((HttpStatusCode.OK, "[]"));
        await client.GetProvidersAsync();

        var auth = handler.Requests[0].Headers.Authorization;
        Assert.NotNull(auth);
        Assert.Equal("Basic", auth!.Scheme);

        string expectedSecret = "s3cr3t";
        string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(auth.Parameter!));
        Assert.Equal($"client-id:{expectedSecret}", decoded);
    }

    [Fact]
    public async Task ValidationError_IsMappedToReadableMessage()
    {
        var (client, _) = Build((HttpStatusCode.UnprocessableEntity,
            """{"detail":[{"loc":["body","receiver_zip"],"msg":"field required"}]}"""));

        var ex = await Assert.ThrowsAsync<ShiptomoreApiException>(() => client.CreateShipmentAsync(SampleShipment()));

        Assert.Equal(422, ex.StatusCode);
        Assert.Contains("receiver_zip", ex.Message);
        Assert.Contains("field required", ex.Message);
    }

    [Fact]
    public async Task Label_IsBase64Decoded()
    {
        string pdfBytes = Convert.ToBase64String(new byte[] { 0x25, 0x50, 0x44, 0x46 }); // %PDF
        var (client, _) = Build((HttpStatusCode.OK, $$"""{"data":"{{pdfBytes}}","format":"pdf"}"""));

        byte[] label = await client.DownloadLabelAsync("abc123", "thermal");

        Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46 }, label);
    }

    [Fact]
    public async Task MissingCredentials_ThrowsWithGuidance()
    {
        var handler = new ScriptedHandler((HttpStatusCode.OK, "[]"));
        var client = new ShiptomoreOfficialApiClient(new HttpClient(handler), () => new ShiptomoreSettings())
        {
            BaseUrl = "https://api.test"
        };

        Assert.False(client.HasCredentials);
        var ex = await Assert.ThrowsAsync<ShiptomoreApiException>(() => client.GetProvidersAsync());
        Assert.Contains("Client ID", ex.Message);
    }

    [Fact]
    public async Task CreateShipment_RequiresSlugInResponse()
    {
        var (client, _) = Build((HttpStatusCode.Created, "{}"));

        await Assert.ThrowsAsync<ShiptomoreApiException>(() => client.CreateShipmentAsync(SampleShipment()));
    }

    [Fact]
    public async Task HasCredentials_TrueWhenBothValuesPresent()
    {
        var (client, _) = Build((HttpStatusCode.OK, "[]"));
        Assert.True(client.HasCredentials);
    }

    [Fact]
    public async Task SearchHsCodes_ParsesContractFields()
    {
        var (client, _) = Build((HttpStatusCode.OK,
            "[{\"hs_code\":\"39264000\",\"description\":\"Statuettes and other ornamental articles, of plastics\",\"us_tariff_rate\":5.3}]"));

        var results = await client.SearchHsCodesAsync("392640");

        var code = Assert.Single(results);
        Assert.Equal("39264000", code.Code);
        Assert.Equal("Statuettes and other ornamental articles, of plastics", code.Description);
        Assert.Equal(5.3, code.UsTariffRate!.Value, 3);
    }

    [Fact]
    public void BuildRequest_ResolvesServiceSlug_Correctly_From_SelectedServiceCode()
    {
        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4210985421,
                BuyerName = "Jessica Benson",
                StreetAddress = "156 Deerfield Ave NE",
                City = "Port Charlotte",
                State = "FL",
                PostalCode = "33952-8113",
                CountryCode = "US",
                Phone = "+12392492326",
                BuyerEmail = "jessica@example.com"
            },
            SelectedSubCarrier = "WIDECT",
            SelectedServiceCode = "widect:widect_standard",
            ServiceType = "WIDECT widect_standard — Shiptomore",
            WeightKg = 0.4,
            WidthCm = 15,
            LengthCm = 20,
            HeightCm = 10,
            HsCode = "3926400000"
        };

        var request = ShiptomoreOfficialShipmentCreationProvider.BuildRequest(context);

        Assert.Equal("widect", request.ProviderSlug);
        Assert.Equal("widect_standard", request.ServiceSlug);
        Assert.NotEqual("widect_widect_standard", request.ServiceSlug);
        Assert.Equal("retail", request.ShipmentType);
    }

    [Fact]
    public void BuildRequest_PopulatesReceiverStateCode_WhenStateIsPresent_EvenIfHasStateIsFalse()
    {
        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4210985421,
                BuyerName = "Jessica Benson",
                StreetAddress = "156 Deerfield Ave NE",
                City = "Port Charlotte",
                State = "FL",
                HasState = false,
                PostalCode = "33952-8113",
                CountryCode = "US"
            },
            SelectedSubCarrier = "WIDECT",
            SelectedServiceCode = "widect:widect_standard"
        };

        var request = ShiptomoreOfficialShipmentCreationProvider.BuildRequest(context);

        Assert.Equal("FL", request.ReceiverStateCode);
        Assert.NotNull(request.ReceiverStateCode);
    }

    [Fact]
    public void BuildRequest_ExtractsStateCode_FromCityOrAddress_WhenStateIsEmpty()
    {
        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4210985421,
                BuyerName = "Jessica Benson",
                StreetAddress = "156 Deerfield Ave NE",
                City = "Port Charlotte, FL",
                State = "",
                PostalCode = "33952",
                CountryCode = "US"
            },
            SelectedSubCarrier = "WIDECT",
            SelectedServiceCode = "widect:widect_standard"
        };

        var request = ShiptomoreOfficialShipmentCreationProvider.BuildRequest(context);

        Assert.Equal("FL", request.ReceiverStateCode);
    }

    [Fact]
    public void BuildRequest_UsesDeclaredValueAndQuantityOverride_WhenProvided()
    {
        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4284069974,
                BuyerName = "Eric Auger",
                StreetAddress = "123 Maple St",
                City = "Montreal",
                State = "QC",
                PostalCode = "H2X 1Y4",
                CountryCode = "CA",
                TotalPrice = 109.25m,
                Items = new List<EtsyOrderItem>
                {
                    new EtsyOrderItem
                    {
                        Title = "Captain Jack Sparrow Resin Statue",
                        Quantity = 2,
                        Price = 109.25m
                    }
                }
            },
            SelectedSubCarrier = "WIDECT",
            SelectedServiceCode = "widect:widect_standard",
            HsCode = "3926400000",
            DeclaredValueUsd = 1.00m,
            DeclaredQuantity = 1
        };

        var request = ShiptomoreOfficialShipmentCreationProvider.BuildRequest(context);

        var line = Assert.Single(request.ProductLines);
        Assert.Equal(1.00m, line.UnitPrice);
        Assert.Equal(1, line.Qty);
        Assert.Equal("widect", request.ProviderSlug);
        Assert.Equal("widect_standard", request.ServiceSlug);
    }

    [Fact]
    public void BuildRequest_FallsBackToOrderItemPrice_WhenDeclaredValueNotProvided()
    {
        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4284069974,
                BuyerName = "Eric Auger",
                StreetAddress = "123 Maple St",
                City = "Montreal",
                State = "QC",
                PostalCode = "H2X 1Y4",
                CountryCode = "CA",
                TotalPrice = 54.50m,
                Items = new List<EtsyOrderItem>
                {
                    new EtsyOrderItem
                    {
                        Title = "Resin Statue",
                        Quantity = 2,
                        Price = 27.25m
                    }
                }
            },
            SelectedSubCarrier = "WIDECT",
            SelectedServiceCode = "widect:widect_standard"
        };

        var request = ShiptomoreOfficialShipmentCreationProvider.BuildRequest(context);

        var line = Assert.Single(request.ProductLines);
        Assert.Equal(27.25m, line.UnitPrice);
        Assert.Equal(2, line.Qty);
    }

    [Fact]
    public void BuildRequest_UsesDeclaredValueOverride_WhenOrderItemsEmpty()
    {
        var context = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4284069974,
                BuyerName = "Eric Auger",
                StreetAddress = "123 Maple St",
                City = "Montreal",
                State = "QC",
                PostalCode = "H2X 1Y4",
                CountryCode = "CA",
                TotalPrice = 93.09m
            },
            SelectedSubCarrier = "WIDECT",
            SelectedServiceCode = "widect:widect_standard",
            DeclaredValueUsd = 1.00m,
            DeclaredQuantity = 1
        };

        var request = ShiptomoreOfficialShipmentCreationProvider.BuildRequest(context);

        var line = Assert.Single(request.ProductLines);
        Assert.Equal(1.00m, line.UnitPrice);
        Assert.Equal(1, line.Qty);
    }
}
