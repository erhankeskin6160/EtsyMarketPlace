namespace EtsyMarketPlace.Application.Tests.EtsyIntegration;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.Shipping;
using Microsoft.Extensions.Options;
using Xunit;

public sealed class EtsyOAuthServiceTests
{
    public class StubShopSettingsRepositoryProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IShopSettingsRepository.GetRawEtsyAppCredentialsAsync))
            {
                return Task.FromResult(("test-keystring", "test-secret", "https://taglero.com/settings/etsy-api"));
            }

            throw new NotImplementedException(targetMethod?.Name);
        }
    }

    private static IShopSettingsRepository CreateStubSettingsRepo() =>
        DispatchProxy.Create<IShopSettingsRepository, StubShopSettingsRepositoryProxy>();

    [Fact]
    public async Task CreatePkceConnectUrlAsync_IncludesShopsWAndRequiredWriteScopes()
    {
        var options = Options.Create(new EtsyApiOptions
        {
            ApiKey = "client_123",
            RedirectUri = "https://taglero.com/settings/etsy-api"
        });
        var service = new EtsyOAuthService(new HttpClient(), options, CreateStubSettingsRepo());

        var result = await service.CreatePkceConnectUrlAsync("53236321");
        var uri = new Uri(result.Url);
        var query = HttpUtility.ParseQueryString(uri.Query);
        var scopes = (query["scope"] ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains("shops_w", scopes);
        Assert.Contains("shops_r", scopes);
        Assert.Contains("listings_r", scopes);
        Assert.Contains("listings_w", scopes);
        Assert.Contains("listings_d", scopes);
        Assert.Contains("transactions_r", scopes);
        Assert.Contains("transactions_w", scopes);
        Assert.Contains("billing_r", scopes);
    }

    [Fact]
    public async Task CreatePkceConnectUrlAsync_MergesMissingShopsWWhenConfigHasLegacyScopes()
    {
        var options = Options.Create(new EtsyApiOptions
        {
            ApiKey = "client_123",
            RedirectUri = "https://taglero.com/settings/etsy-api",
            Scopes = ["listings_r", "listings_w", "shops_r", "transactions_r", "billing_r", "address_r"]
        });
        var service = new EtsyOAuthService(new HttpClient(), options, CreateStubSettingsRepo());

        var result = await service.CreatePkceConnectUrlAsync("53236321");
        var uri = new Uri(result.Url);
        var query = HttpUtility.ParseQueryString(uri.Query);
        var scopes = (query["scope"] ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains("shops_w", scopes);
        Assert.Contains("transactions_w", scopes);
        Assert.Contains("listings_d", scopes);
        Assert.Contains("address_r", scopes);
        Assert.Equal(scopes.Length, scopes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task CreateAuthorizationUrlAsync_IncludesShopsWScope()
    {
        var options = Options.Create(new EtsyApiOptions
        {
            ApiKey = "client_123",
            RedirectUri = "https://taglero.com/settings/etsy-api",
            Scopes = ["shops_r"]
        });
        var service = new EtsyOAuthService(new HttpClient(), options, CreateStubSettingsRepo());

        var url = await service.CreateAuthorizationUrlAsync("user-1", "state-xyz");
        var uri = new Uri(url);
        var query = HttpUtility.ParseQueryString(uri.Query);
        var scopes = (query["scope"] ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains("shops_w", scopes);
    }

    [Fact]
    public void BuildLogisticsWriteErrorMessage_FormatsFriendlyReconnectGuidanceOn403MissingShopsW()
    {
        var rawBody = """{"error":"Access token lacks scope for this request (requires scope: shops_w)."}""";

        var message = EtsyLogisticsApiClient.BuildLogisticsWriteErrorMessage(
            "Etsy kargo profili oluşturulamadı",
            403,
            rawBody);

        Assert.Contains("shops_w", message);
        Assert.Contains("Etsy ile Yetkilendir", message);
        Assert.Contains("HTTP 403", message);
    }

    [Fact]
    public void BuildLogisticsWriteErrorMessage_PreservesRawMessageForOtherErrors()
    {
        var rawBody = """{"error":"Invalid delivery days range"}""";

        var message = EtsyLogisticsApiClient.BuildLogisticsWriteErrorMessage(
            "Etsy kargo profili oluşturulamadı",
            400,
            rawBody);

        Assert.Equal($"Etsy kargo profili oluşturulamadı (HTTP 400): {rawBody}", message);
    }
}
