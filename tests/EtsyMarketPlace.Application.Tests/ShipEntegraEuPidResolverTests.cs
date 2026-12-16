namespace EtsyMarketPlace.Application.Tests;

using EtsyMarketPlace.Application.Shipping;
using Xunit;

public sealed class ShipEntegraEuPidResolverTests
{
    [Theory]
    [InlineData("IT")]
    [InlineData("DE")]
    [InlineData("FR")]
    [InlineData("NL")]
    [InlineData("ES")]
    [InlineData("it")]
    public void Resolve_ReturnsEuPidFields_ForEuCountries(string countryCode)
    {
        var pid = ShipEntegraEuPidResolver.Resolve(countryCode, listingId: 1854321900, receiptId: 4279827950, itemIndex: 0);

        Assert.Equal("ETSY-1854321900", pid.MerchantPid);
        Assert.Equal("ETSY-1854321900", pid.Sku);
        Assert.Equal("MP-1854321900", pid.ManufacturerPid);
        Assert.Equal("Y081", pid.StandardizedPid);
    }

    [Fact]
    public void Resolve_FallsBackToReceiptId_WhenListingIdIsMissing()
    {
        var pid = ShipEntegraEuPidResolver.Resolve("IT", listingId: 0, receiptId: 4279827950, itemIndex: 1);

        Assert.Equal("ETSY-4279827950-2", pid.MerchantPid);
        Assert.Equal("MP-4279827950-2", pid.ManufacturerPid);
        Assert.Equal("Y081", pid.StandardizedPid);
    }

    [Theory]
    [InlineData("US")]
    [InlineData("GB")]
    [InlineData("CA")]
    [InlineData("AU")]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_ReturnsNullFields_ForNonEuCountries(string? countryCode)
    {
        var pid = ShipEntegraEuPidResolver.Resolve(countryCode, listingId: 1854321900, receiptId: 4279827950, itemIndex: 0);

        Assert.Null(pid.Sku);
        Assert.Null(pid.MerchantPid);
        Assert.Null(pid.ManufacturerPid);
        Assert.Null(pid.StandardizedPid);
    }
}
