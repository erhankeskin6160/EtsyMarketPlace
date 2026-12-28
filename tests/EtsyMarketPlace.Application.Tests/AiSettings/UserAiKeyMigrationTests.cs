namespace EtsyMarketPlace.Application.Tests.AiSettings;

using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.Settings;
using Xunit;

public sealed class UserAiKeyMigrationTests
{
    private sealed class InMemoryUserAiSettingsRepo : IUserAiSettingsRepository
    {
        private readonly Dictionary<string, string> _store = new(StringComparer.Ordinal);

        public Task<string?> GetUserAiSettingsJsonAsync(string userId, CancellationToken cancellationToken = default)
        {
            _store.TryGetValue(userId, out var json);
            return Task.FromResult(json);
        }

        public Task SaveUserAiSettingsJsonAsync(string userId, string settingsJson, CancellationToken cancellationToken = default)
        {
            _store[userId] = settingsJson;
            return Task.CompletedTask;
        }

        public Task DeleteUserAiSettingsAsync(string userId, CancellationToken cancellationToken = default)
        {
            _store.Remove(userId);
            return Task.CompletedTask;
        }
    }

    private sealed class StubShopSettingsRepo : IShopSettingsRepository
    {
        private readonly Dictionary<string, string> _shopAi = new(StringComparer.Ordinal);

        public Task<string?> GetAiSettingsJsonAsync(string shopId, CancellationToken cancellationToken = default)
        {
            _shopAi.TryGetValue(shopId, out var json);
            return Task.FromResult(json);
        }

        public Task SaveAiSettingsJsonAsync(string shopId, string settingsJson, CancellationToken cancellationToken = default)
        {
            _shopAi[shopId] = settingsJson;
            return Task.CompletedTask;
        }

        public Task<TelegramShopSettings?> GetTelegramSettingsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<TelegramShopSettings?>(null);
        public Task<TelegramShopSettings> SaveTelegramSettingsAsync(SaveTelegramSettingsRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<CarrierSessionRecord>> GetCarrierSessionsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<CarrierSessionRecord>>([]);
        public Task<CarrierSessionRecord> SaveCarrierSessionAsync(SaveCarrierSessionRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<EtsyAppCredentialsRecord?> GetEtsyAppCredentialsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<EtsyAppCredentialsRecord?>(null);
        public Task<(string Keystring, string SharedSecret, string RedirectUri)> GetRawEtsyAppCredentialsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult((string.Empty, string.Empty, string.Empty));
        public Task<EtsyAppCredentialsRecord> SaveEtsyAppCredentialsAsync(SaveEtsyAppCredentialsRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<SavedListingAuditRecord>> GetListingAuditsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<SavedListingAuditRecord>>([]);
        public Task SaveListingAuditAsync(SaveListingAuditRecordRequest request, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<string?> GetPaymentReserveSnapshotJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task SavePaymentReserveSnapshotJsonAsync(string shopId, string snapshotJson, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task MigrateUserAiKeysCommand_MergesWithoutOverwritingExistingServerKeys_AndReturnsMaskedSummaryOnly()
    {
        var userRepo = new InMemoryUserAiSettingsRepo();
        var shopRepo = new StubShopSettingsRepo();

        // User already has Gemini key on server; does NOT have DeepSeek or OpenAI yet
        await userRepo.SaveUserAiSettingsJsonAsync(
            "user-42",
            """{"provider":"Gemini","geminiApiKey":"AIza-server-existing-1234","geminiModel":"gemini-2.5-flash"}""");

        var handler = new MigrateUserAiKeysHandler(userRepo, shopRepo);
        var legacyJson = """
        {
            "provider": "DeepSeek",
            "geminiApiKey": "AIza-legacy-should-NOT-overwrite-9999",
            "deepSeekApiKey": "sk-deepseek-legacy-5678",
            "openAiApiKey": "sk-proj-openai-legacy-4321",
            "deepSeekModel": "deepseek-reasoner"
        }
        """;

        var response = await handler.Handle(new MigrateUserAiKeysCommand("53236321", legacyJson, UserId: "user-42"), CancellationToken.None);

        Assert.True(response.Success);
        var dto = Assert.IsType<MigrateUserAiKeysResultDto>(response.Data);
        Assert.True(dto.Migrated);
        Assert.Contains(AiProviderNames.DeepSeek, dto.MigratedProviders);
        Assert.Contains(AiProviderNames.OpenAI, dto.MigratedProviders);
        Assert.DoesNotContain(AiProviderNames.Gemini, dto.MigratedProviders);

        // Zero raw keys echoed in response
        var serializedDto = JsonSerializer.Serialize(dto);
        Assert.DoesNotContain("AIza-server-existing-1234", serializedDto);
        Assert.DoesNotContain("AIza-legacy-should-NOT-overwrite-9999", serializedDto);
        Assert.DoesNotContain("sk-deepseek-legacy-5678", serializedDto);
        Assert.DoesNotContain("sk-proj-openai-legacy-4321", serializedDto);

        // Summary carries masked values via AiPriceCalculator.MaskApiKey
        Assert.True(dto.Summary.KeyStatus["gemini"].HasKey);
        Assert.Equal(AiPriceCalculator.MaskApiKey("AIza-server-existing-1234"), dto.Summary.KeyStatus["gemini"].MaskedKey);
        Assert.True(dto.Summary.KeyStatus["deepSeek"].HasKey);
        Assert.Equal(AiPriceCalculator.MaskApiKey("sk-deepseek-legacy-5678"), dto.Summary.KeyStatus["deepSeek"].MaskedKey);
        Assert.True(dto.Summary.KeyStatus["openAi"].HasKey);
        Assert.Equal(AiPriceCalculator.MaskApiKey("sk-proj-openai-legacy-4321"), dto.Summary.KeyStatus["openAi"].MaskedKey);

        // Stored encrypted payload preserved existing server Gemini key and kept existing provider
        var storedJson = await userRepo.GetUserAiSettingsJsonAsync("user-42");
        Assert.Contains("AIza-server-existing-1234", storedJson);
        Assert.DoesNotContain("AIza-legacy-should-NOT-overwrite-9999", storedJson);
        Assert.Contains("sk-deepseek-legacy-5678", storedJson);
        Assert.Contains("sk-proj-openai-legacy-4321", storedJson);

        // Idempotent second run makes no changes
        var secondResponse = await handler.Handle(new MigrateUserAiKeysCommand("53236321", legacyJson, UserId: "user-42"), CancellationToken.None);
        var secondDto = Assert.IsType<MigrateUserAiKeysResultDto>(secondResponse.Data);
        Assert.False(secondDto.Migrated);
        Assert.Empty(secondDto.MigratedProviders);
    }

    [Fact]
    public async Task MigrateUserAiKeysCommand_RejectsUnauthenticatedOrInvalidPayload()
    {
        var handler = new MigrateUserAiKeysHandler(new InMemoryUserAiSettingsRepo(), new StubShopSettingsRepo());

        var unauth = await handler.Handle(new MigrateUserAiKeysCommand("53236321", """{"geminiApiKey":"AIza-1"}""", UserId: null), CancellationToken.None);
        Assert.False(unauth.Success);
        Assert.Equal((int)HttpStatusCode.Unauthorized, unauth.StatusCode);

        var empty = await handler.Handle(new MigrateUserAiKeysCommand("53236321", "  ", UserId: "user-1"), CancellationToken.None);
        Assert.False(empty.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, empty.StatusCode);

        var invalidJson = await handler.Handle(new MigrateUserAiKeysCommand("53236321", "not-json", UserId: "user-1"), CancellationToken.None);
        Assert.False(invalidJson.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, invalidJson.StatusCode);
    }

    [Fact]
    public async Task GetAiSettingsSummaryRequest_ReturnsMaskedKeysAndZeroPlaintextKeys()
    {
        var userRepo = new InMemoryUserAiSettingsRepo();
        var shopRepo = new StubShopSettingsRepo();

        await userRepo.SaveUserAiSettingsJsonAsync(
            "user-7",
            """{"provider":"Claude","claudeApiKey":"sk-ant-secret-key-9876","grokApiKey":"xai-grok-secret-1122","claudeModel":"claude-3-7-sonnet-20250219"}""");

        var handler = new GetAiSettingsSummaryHandler(userRepo, shopRepo);
        var res = await handler.Handle(new GetAiSettingsSummaryRequest("53236321", UserId: "user-7"), CancellationToken.None);

        Assert.True(res.Success);
        var summary = Assert.IsType<AiSettingsSummaryDto>(res.Data);
        Assert.True(summary.Exists);
        Assert.Equal("Claude", summary.Provider);
        Assert.True(summary.KeyStatus["claude"].HasKey);
        Assert.Equal(AiPriceCalculator.MaskApiKey("sk-ant-secret-key-9876"), summary.KeyStatus["claude"].MaskedKey);
        Assert.True(summary.KeyStatus["grok"].HasKey);
        Assert.Equal(AiPriceCalculator.MaskApiKey("xai-grok-secret-1122"), summary.KeyStatus["grok"].MaskedKey);
        Assert.False(summary.KeyStatus["gemini"].HasKey);
        Assert.Equal(string.Empty, summary.KeyStatus["gemini"].MaskedKey);

        var json = JsonSerializer.Serialize(summary);
        Assert.DoesNotContain("sk-ant-secret-key-9876", json);
        Assert.DoesNotContain("xai-grok-secret-1122", json);

        // Unauthenticated returns 401
        var unauth = await handler.Handle(new GetAiSettingsSummaryRequest("53236321", UserId: null), CancellationToken.None);
        Assert.False(unauth.Success);
        Assert.Equal((int)HttpStatusCode.Unauthorized, unauth.StatusCode);
    }

    [Fact]
    public async Task SaveAiSettingsHandler_PreservesExistingKeysWhenEmptyOrMasked_AndClearsOnlyExplicitClearKeys()
    {
        var userRepo = new InMemoryUserAiSettingsRepo();
        var shopRepo = new StubShopSettingsRepo();

        await userRepo.SaveUserAiSettingsJsonAsync(
            "user-99",
            """{"provider":"Gemini","geminiApiKey":"AIza-secret-keep-1111","openAiApiKey":"sk-proj-secret-clear-2222","deepSeekApiKey":"sk-ds-secret-update-3333"}""");

        var saveHandler = new SaveAiSettingsHandler(userRepo, shopRepo);

        var incomingJson = $$"""
        {
            "provider": "OpenAI",
            "geminiApiKey": "{{AiPriceCalculator.MaskApiKey("AIza-secret-keep-1111")}}",
            "openAiApiKey": "",
            "deepSeekApiKey": "sk-ds-brand-new-4444",
            "claudeApiKey": "   ",
            "clearKeys": ["openAiApiKey"]
        }
        """;

        var saveRes = await saveHandler.Handle(new SaveAiSettingsCommandRequest("53236321", incomingJson, UserId: "user-99"), CancellationToken.None);
        Assert.True(saveRes.Success);

        var storedJson = await userRepo.GetUserAiSettingsJsonAsync("user-99");
        Assert.NotNull(storedJson);

        using var doc = JsonDocument.Parse(storedJson!);
        var root = doc.RootElement;

        // Masked incoming key preserved original server secret
        Assert.Equal("AIza-secret-keep-1111", root.GetProperty("geminiApiKey").GetString());
        // Explicitly listed in clearKeys -> cleared to empty
        Assert.Equal(string.Empty, root.GetProperty("openAiApiKey").GetString());
        // New plaintext key updated
        Assert.Equal("sk-ds-brand-new-4444", root.GetProperty("deepSeekApiKey").GetString());
        // clearKeys metadata stripped before persistence
        Assert.False(root.TryGetProperty("clearKeys", out _));
    }

    [Fact]
    public async Task SaveAiSettingsHandler_PreservesExistingKeyWhenIncomingIsEmptyAndNotInClearKeys()
    {
        var userRepo = new InMemoryUserAiSettingsRepo();
        var shopRepo = new StubShopSettingsRepo();

        await userRepo.SaveUserAiSettingsJsonAsync(
            "user-100",
            """{"provider":"Gemini","geminiApiKey":"AIza-keep-me-5555","evrenApiKey":"evren_llm_keep-6666"}""");

        var saveHandler = new SaveAiSettingsHandler(userRepo, shopRepo);
        var incomingJson = """{"provider":"Gemini","geminiApiKey":"","evrenApiKey":"****"}""";

        var saveRes = await saveHandler.Handle(new SaveAiSettingsCommandRequest("53236321", incomingJson, UserId: "user-100"), CancellationToken.None);
        Assert.True(saveRes.Success);

        var storedJson = await userRepo.GetUserAiSettingsJsonAsync("user-100");
        using var doc = JsonDocument.Parse(storedJson!);
        Assert.Equal("AIza-keep-me-5555", doc.RootElement.GetProperty("geminiApiKey").GetString());
        Assert.Equal("evren_llm_keep-6666", doc.RootElement.GetProperty("evrenApiKey").GetString());
    }
}
