namespace EtsyMarketPlace.Application.Tests;

using EtsyMarketPlace.Application.Shipping;
using Xunit;

/// <summary>
/// shippingType politikasını doğrular: ABD DDP(1) canlıda çalışıyor; diğer ülkelerde
/// alan boş bırakılır (panel manuel akışı da boş bırakır; GB için DDP sunucuda
/// reddedildi — 29.09.2026 canlı trafik).
/// </summary>
public sealed class ShipEntegraShippingTypeResolverTests
{
    [Theory]
    [InlineData("US", 1)]
    [InlineData("us", 1)]
    [InlineData(" US ", 1)]
    [InlineData("GB", null)]
    [InlineData("UK", null)]
    [InlineData("DE", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Resolve_UsIcinDdp_DigerlerindeNull(string? country, int? expected)
        => Assert.Equal(expected, ShipEntegraShippingTypeResolver.Resolve(country));

    [Theory]
    [InlineData("IT", "IM3720000224", 3)]
    [InlineData("DE", "IM3720000224", 3)]
    [InlineData("FR", "IM3720000224", 3)]
    [InlineData("GB", "370 6004 28", 5)]
    [InlineData("UK", "370 6004 28", 5)]
    [InlineData("NO", "2024926", 7)]
    [InlineData("IT", "", null)]
    [InlineData("IT", null, null)]
    [InlineData("US", "IM3720000224", 1)]
    public void Resolve_WithIoss_MapsIossHmrcVoecCorrectly(string? country, string? ioss, int? expected)
        => Assert.Equal(expected, ShipEntegraShippingTypeResolver.Resolve(country, ioss));
}
