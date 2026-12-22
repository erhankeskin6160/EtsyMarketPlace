using System;
using System.Collections.Generic;
using EtsyMarketPlace.Application.Orders;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.Orders;

public sealed class EtsyFulfillmentStatusResolutionTests
{
    private static EtsyFulfillmentReceipt BuildReceipt(
        bool wasShipped = false,
        bool isCanceled = false,
        string etsyStatus = "Paid",
        IReadOnlyList<string>? trackingCodes = null) =>
        new(
            ReceiptId: 4290487311L,
            BuyerName: "PatrickLeifeld",
            BuyerEmail: "buyer@example.com",
            Phone: string.Empty,
            StreetAddress: "Main St 1",
            SecondAddress: string.Empty,
            City: "Essen",
            State: string.Empty,
            PostalCode: "45127",
            CountryCode: "DE",
            CountryName: "Germany",
            IossNumber: "IM3720000224",
            TotalPrice: 163.92m,
            Currency: "USD",
            CreatedAt: DateTimeOffset.UtcNow.AddDays(-2),
            WasShipped: wasShipped,
            TrackingCodes: trackingCodes ?? Array.Empty<string>(),
            Lines: Array.Empty<EtsyFulfillmentLine>(),
            IsCanceled: isCanceled,
            EtsyStatus: etsyStatus);

    [Fact]
    public void ShippedOnEtsyWithoutTrackingCode_ResolvesAsShipped()
    {
        var receipt = BuildReceipt(wasShipped: true, etsyStatus: "Completed", trackingCodes: Array.Empty<string>());

        var status = EtsyFulfillmentQueuePolicy.ResolveFulfillmentStatus(receipt, null);

        Assert.Equal("shipped", status);
        Assert.False(EtsyFulfillmentQueuePolicy.ShouldInclude(receipt, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void CompletedStatusWithNoTrackingPlaceholder_ResolvesAsShipped()
    {
        var receipt = BuildReceipt(wasShipped: false, etsyStatus: "Completed", trackingCodes: ["No tracking"]);

        var status = EtsyFulfillmentQueuePolicy.ResolveFulfillmentStatus(receipt, "No tracking");

        Assert.Equal("shipped", status);
        Assert.False(EtsyFulfillmentQueuePolicy.ShouldInclude(receipt, DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData(true, "Paid")]
    [InlineData(false, "Canceled")]
    [InlineData(false, "Cancelled")]
    public void CanceledOrder_ResolvesAsCanceledAndExcludedFromPending(bool isCanceled, string etsyStatus)
    {
        var receipt = BuildReceipt(wasShipped: false, isCanceled: isCanceled, etsyStatus: etsyStatus);

        var status = EtsyFulfillmentQueuePolicy.ResolveFulfillmentStatus(receipt, null);

        Assert.Equal("canceled", status);
        Assert.False(EtsyFulfillmentQueuePolicy.ShouldInclude(receipt, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void PaidUnshippedOrderWithoutTracking_ResolvesAsUnfulfilled()
    {
        var receipt = BuildReceipt(wasShipped: false, isCanceled: false, etsyStatus: "Paid");

        var status = EtsyFulfillmentQueuePolicy.ResolveFulfillmentStatus(receipt, string.Empty);

        Assert.Equal("unfulfilled", status);
        Assert.True(EtsyFulfillmentQueuePolicy.ShouldInclude(receipt, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void UnshippedOnEtsyButValidLocalTrackingEntered_ResolvesAsShipped()
    {
        var receipt = BuildReceipt(wasShipped: false, isCanceled: false, etsyStatus: "Paid");

        var status = EtsyFulfillmentQueuePolicy.ResolveFulfillmentStatus(receipt, "1Z999AA10123456784");

        Assert.Equal("shipped", status);
    }
}
