namespace EtsyMarketPlace.Application.Tests.AdminOperations;

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.AdminOperations;
using AuthAppUser = EtsyMarketPlace.Application.Auth.AppUser;
using Xunit;

public sealed class AdminOperationsTests
{
    [Fact]
    public void ClassifyTokenHealth_CategorizesMissingExpiredExpiringAndHealthy()
    {
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(TokenHealthStatuses.Missing, AdminOperationsCalculator.ClassifyTokenHealth(null, false, now).Status);
        Assert.Equal(TokenHealthStatuses.Expired, AdminOperationsCalculator.ClassifyTokenHealth(now.AddMinutes(-5), false, now).Status);
        Assert.Equal(TokenHealthStatuses.ExpiringSoon, AdminOperationsCalculator.ClassifyTokenHealth(now.AddMinutes(10), false, now).Status);
        Assert.Equal(TokenHealthStatuses.Healthy, AdminOperationsCalculator.ClassifyTokenHealth(now.AddMinutes(45), false, now).Status);
    }

    [Fact]
    public void AggregateByProvider_ComputesCostAndErrorRateAccurately()
    {
        var records = new List<AiUsageRecord>
        {
            new() { Provider = "Gemini", ModuleName = "AiAudit", TotalTokens = 1000, EstimatedCostUsd = 0.05m, EstimatedCostTry = 2.40m, Status = "Başarılı" },
            new() { Provider = "Gemini", ModuleName = "Shopier", TotalTokens = 500, EstimatedCostUsd = 0.02m, EstimatedCostTry = 0.96m, Status = "Hata (429)" },
            new() { Provider = "OpenAI", ModuleName = "FastCreator", TotalTokens = 2000, EstimatedCostUsd = 0.10m, EstimatedCostTry = 4.80m, Status = "Başarılı" }
        };

        var result = AdminOperationsCalculator.AggregateByProvider(records);

        Assert.Equal(2, result.Count);
        Assert.Equal("OpenAI", result[0].Provider);
        Assert.Equal(0m, result[0].ErrorRatePercent);
        Assert.Equal("Gemini", result[1].Provider);
        Assert.Equal(2, result[1].RequestCount);
        Assert.Equal(1, result[1].ErrorCount);
        Assert.Equal(50.0m, result[1].ErrorRatePercent);
        Assert.Equal(0.07m, result[1].TotalCostUsd);
    }

    [Fact]
    public void EvaluateBudget_TriggersWarningAndExceededCorrectly()
    {
        var (pct1, warn1, exc1) = AdminOperationsCalculator.EvaluateBudget(42m, 50m, 80);
        Assert.Equal(84.0m, pct1);
        Assert.True(warn1);
        Assert.False(exc1);

        var (pct2, warn2, exc2) = AdminOperationsCalculator.EvaluateBudget(55m, 50m, 80);
        Assert.Equal(110.0m, pct2);
        Assert.False(warn2);
        Assert.True(exc2);
    }

    [Fact]
    public async Task AdminRefreshShopTokenHandler_ReturnsBadRequest_WhenNoRefreshToken()
    {
        var handler = new AdminRefreshShopTokenHandler(
            new FakeTokenStore(null),
            new FakeOAuthService(),
            new StubUserRepo());

        var res = await handler.Handle(new AdminRefreshShopTokenCommand("53236321", "a1", "Admin", "127.0.0.1"), CancellationToken.None);

        Assert.False(res.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task AdminRefreshShopTokenHandler_RefreshesAndWritesAuditLog()
    {
        var tokenStore = new FakeTokenStore(new EtsyOAuthToken("old_acc", "ref_123", DateTimeOffset.UtcNow.AddMinutes(-5), "Bearer"));
        var userRepo = new StubUserRepo();
        var handler = new AdminRefreshShopTokenHandler(tokenStore, new FakeOAuthService(), userRepo);

        var res = await handler.Handle(new AdminRefreshShopTokenCommand("53236321", "a1", "Admin", "127.0.0.1"), CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal("new_acc", tokenStore.Saved?.AccessToken);
        Assert.Single(userRepo.AuditLogs);
        Assert.Equal("AdminRefreshShopToken", userRepo.AuditLogs[0].Action);
    }

    [Fact]
    public void SaveAiGovernancePolicyValidator_RejectsInvalidProviderAndThreshold()
    {
        var validator = new SaveAiGovernancePolicyCommandValidator();
        var res = validator.Validate(new SaveAiGovernancePolicyCommand(
            new SaveAiGovernancePolicyDto("UnknownAI", "Gemini", true, -10m, 5),
            "admin", "Admin", null));

        Assert.False(res.IsValid);
    }

    private sealed class FakeTokenStore(EtsyOAuthToken? current) : IEtsyTokenStore
    {
        public EtsyOAuthToken? Saved { get; private set; }
        public Task<EtsyOAuthToken?> GetAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult(current);
        public Task SaveAsync(string shopId, EtsyOAuthToken token, CancellationToken cancellationToken = default) { Saved = token; return Task.CompletedTask; }
        public Task<IReadOnlyList<EtsyConnectedShopDto>> GetConnectedShopsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyConnectedShopDto>>([]);
    }

    private sealed class FakeOAuthService : IEtsyOAuthService
    {
        public Task<string> CreateAuthorizationUrlAsync(string userId, string state, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EtsyOAuthConnectUrlResult> CreatePkceConnectUrlAsync(string shopId, string? redirectUri = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EtsyOAuthToken> ExchangeCodeAsync(string shopId, string code, string codeVerifier, string? redirectUri = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EtsyOAuthToken> ExchangeCodeWithPkceAsync(string shopId, string code, string? state = null, string? codeVerifier = null, string? redirectUri = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EtsyOAuthToken> RefreshTokenAsync(string shopId, string refreshToken, CancellationToken cancellationToken = default)
            => Task.FromResult(new EtsyOAuthToken("new_acc", refreshToken, DateTimeOffset.UtcNow.AddHours(1), "Bearer"));
    }

    private sealed class StubUserRepo : IUserRepository
    {
        public List<AuditLogEntry> AuditLogs { get; } = [];
        public Task<AuthAppUser?> GetByIdAsync(string id, CancellationToken cancellationToken = default) => Task.FromResult<AuthAppUser?>(null);
        public Task<AuthAppUser?> GetByUsernameOrEmailAsync(string identifier, CancellationToken cancellationToken = default) => Task.FromResult<AuthAppUser?>(null);
        public Task<IReadOnlyList<AuthAppUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AuthAppUser>>([]);
        public Task CreateUserAsync(AuthAppUser user, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateUserAsync(AuthAppUser user, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdatePasswordAsync(string id, string passwordHash, string passwordSalt, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateLastLoginAsync(string id, DateTimeOffset lastLoginAt, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddAuditLogAsync(AuditLogEntry entry, CancellationToken cancellationToken = default) { AuditLogs.Add(entry); return Task.CompletedTask; }
        public Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int limit = 100, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AuditLogEntry>>(AuditLogs);
    }
}
