using EtsyMarketPlace.Application.Shipping;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.Shipping;

public sealed class CarrierCustomsAndHsSearchTests
{
    [Fact]
    public void HsCodeCatalogSearch_FiltersByKeyword_AndClampsLimit()
    {
        var ceramic = HsCodeCatalogSearchService.Search("ceramic mug");
        Assert.Contains(ceramic, item => item.Code == "6912002510");

        var clamped = HsCodeCatalogSearchService.Search(string.Empty, limit: 3);
        Assert.Equal(3, clamped.Count);
    }

    [Theory]
    [InlineData("aras", "widect", "Eco", 2.75)]
    [InlineData("aras", "UPS", "Express", 3.75)]
    [InlineData("navlungo", "Widect", "Eco", 1.50)]
    [InlineData("navlungo", "FedEx", "Express", 4.50)]
    [InlineData("shiptomore", "FedEx", "Priority", 2.50)]
    public void ResolveCarrierDdpProcessingFee_ReturnsExpectedCalibratedFees(
        string carrierKey,
        string subCarrier,
        string serviceCode,
        decimal expectedUsd)
    {
        var (feeUsd, _, label) = CarrierCustomsAndNamingHelper.ResolveCarrierDdpProcessingFee(
            carrierKey, subCarrier, serviceCode);

        Assert.Equal(expectedUsd, feeUsd);
        Assert.False(string.IsNullOrWhiteSpace(label));
    }

    [Fact]
    public void ApplyCustomsBreakdownToQuote_ComputesDutiesAndGrandTotalAccurately()
    {
        var quote = new UnifiedCarrierQuoteDto { PriceUsd = 12.00m };

        CarrierCustomsAndNamingHelper.ApplyCustomsBreakdownToQuote(
            quote,
            declaredTotalUsd: 50.00m,
            hsCode: "3926400000",
            generalRatePercent: 5.3m,
            additionalRatePercent: 10.0m,
            additionalHtsCode: "9903.01.25",
            processingFeeUsd: 2.75m,
            processingFeeListUsd: null,
            processingFeeLabel: "Aras DDP",
            customsSourceBadge: "HTS",
            usdTry: 40.0m);

        Assert.True(quote.HasCustomsBreakdown);
        Assert.Equal(2.65m, quote.GeneralDutyUsd);
        Assert.Equal(5.00m, quote.AdditionalDutyUsd);
        Assert.Equal(7.65m, quote.TaxAndDutySubtotalUsd);
        Assert.Equal(10.40m, quote.FastCustomsPaymentUsd);
        Assert.Equal(22.40m, quote.GrandTotalUsd);
        Assert.Equal(896.00m, quote.GrandTotalTry);
    }
}
