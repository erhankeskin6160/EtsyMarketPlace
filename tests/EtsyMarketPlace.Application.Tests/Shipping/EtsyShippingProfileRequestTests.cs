namespace EtsyMarketPlace.Application.Tests.Shipping;

using System.Linq;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Infrastructure.Shipping;
using Xunit;

public sealed class EtsyShippingProfileRequestTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("none")]
    [InlineData("NONE")]
    public void BuildCreateShippingProfileFormFields_EverywhereElse_UsesOriginCountryInitiallyAndFlagsEverywhereFollowUp(string? region)
    {
        var command = new CreateEtsyShippingProfileCommand(
            ShopId: "53236321",
            Title: "TR-Global 3-7d Free",
            OriginCountryIso: "TR",
            OriginPostalCode: null,
            PrimaryCost: 0m,
            SecondaryCost: 0m,
            DestinationCountryIso: null,
            DestinationRegion: region,
            MinDeliveryDays: 3,
            MaxDeliveryDays: 7);

        var fields = EtsyLogisticsApiClient.BuildCreateShippingProfileFormFields(command, out var needsEverywhere);

        Assert.True(needsEverywhere);
        Assert.Contains(fields, kv => kv.Key == "destination_country_iso" && kv.Value == "TR");
        Assert.DoesNotContain(fields, kv => kv.Key == "destination_region");
    }

    [Theory]
    [InlineData("eu")]
    [InlineData("non_eu")]
    public void BuildCreateShippingProfileFormFields_ValidRegion_SendsDestinationRegionWithoutFollowUp(string region)
    {
        var command = new CreateEtsyShippingProfileCommand(
            ShopId: "53236321",
            Title: "TR-EU 3-7d Free",
            OriginCountryIso: "TR",
            OriginPostalCode: null,
            PrimaryCost: 0m,
            SecondaryCost: 0m,
            DestinationCountryIso: null,
            DestinationRegion: region,
            MinDeliveryDays: 3,
            MaxDeliveryDays: 7);

        var fields = EtsyLogisticsApiClient.BuildCreateShippingProfileFormFields(command, out var needsEverywhere);

        Assert.False(needsEverywhere);
        Assert.Contains(fields, kv => kv.Key == "destination_region" && kv.Value == region);
        Assert.DoesNotContain(fields, kv => kv.Key == "destination_country_iso");
    }

    [Fact]
    public void BuildCreateShippingProfileFormFields_SpecificCountry_SendsDestinationCountryIsoWithoutFollowUp()
    {
        var command = new CreateEtsyShippingProfileCommand(
            ShopId: "53236321",
            Title: "TR-US 3-7d Free",
            OriginCountryIso: "TR",
            OriginPostalCode: null,
            PrimaryCost: 0m,
            SecondaryCost: 0m,
            DestinationCountryIso: "us",
            DestinationRegion: null,
            MinDeliveryDays: 3,
            MaxDeliveryDays: 7);

        var fields = EtsyLogisticsApiClient.BuildCreateShippingProfileFormFields(command, out var needsEverywhere);

        Assert.False(needsEverywhere);
        Assert.Contains(fields, kv => kv.Key == "destination_country_iso" && kv.Value == "US");
        Assert.DoesNotContain(fields, kv => kv.Key == "destination_region");
    }
}
