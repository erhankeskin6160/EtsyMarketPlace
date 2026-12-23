namespace EtsyMarketPlace.Application.Tests.FeatureFlags;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.FeatureFlags;
using EtsyMarketPlace.Application.Features.FeatureFlags;
using EtsyMarketPlace.Domain.Entities;
using AuthAppUser = EtsyMarketPlace.Application.Auth.AppUser;
using Xunit;

public sealed class FeatureFlagEvaluatorTests
{
    [Theory]
    [InlineData(FeatureFlagRolloutModes.Disabled, "Admin", false)]
    [InlineData(FeatureFlagRolloutModes.Disabled, "StoreOwner", false)]
    [InlineData(FeatureFlagRolloutModes.AdminOnly, "Admin", true)]
    [InlineData(FeatureFlagRolloutModes.AdminOnly, "SuperAdmin", true)]
    [InlineData(FeatureFlagRolloutModes.AdminOnly, "StoreOwner", false)]
    [InlineData(FeatureFlagRolloutModes.Public, "StoreOwner", true)]
    [InlineData(FeatureFlagRolloutModes.Public, "Demo", true)]
    public void Evaluate_HonorsRolloutModes(string mode, string role, bool expected)
    {
        var flag = BuildFlag("shopier_export", mode);
        var evaluator = new FeatureFlagEvaluator(new InMemoryFeatureFlagRepository([flag]));
        var ctx = new FeatureFlagEvaluationContext("u-1", role, ["53236321"]);

        Assert.Equal(expected, evaluator.Evaluate(flag, ctx));
    }

    [Fact]
    public void Evaluate_BetaMode_AllowsWhitelistedUserOrShop_AndDeniesOthers()
    {
        var flag = BuildFlag("shopier_export", FeatureFlagRolloutModes.Beta, betaUsers: ["u-beta"], betaShops: ["999999"]);
        var evaluator = new FeatureFlagEvaluator(new InMemoryFeatureFlagRepository([flag]));

        Assert.True(evaluator.Evaluate(flag, new FeatureFlagEvaluationContext("u-beta", "StoreOwner", [])));
        Assert.True(evaluator.Evaluate(flag, new FeatureFlagEvaluationContext("u-other", "StoreOwner", ["999999"])));
        Assert.True(evaluator.Evaluate(flag, new FeatureFlagEvaluationContext("u-other", "StoreOwner", [], ActiveShopId: "999999")));
        Assert.True(evaluator.Evaluate(flag, new FeatureFlagEvaluationContext("u-admin", "Admin", [])));
        Assert.False(evaluator.Evaluate(flag, new FeatureFlagEvaluationContext("u-other", "StoreOwner", ["111111"])));
    }

    [Fact]
    public async Task IsEnabledAsync_DefaultsShopierExportToAdminOnly_WhenNotPersisted()
    {
        var evaluator = new FeatureFlagEvaluator(new InMemoryFeatureFlagRepository([]));

        Assert.True(await evaluator.IsEnabledAsync("shopier_export", new FeatureFlagEvaluationContext("a", "Admin", [])));
        Assert.False(await evaluator.IsEnabledAsync("shopier_export", new FeatureFlagEvaluationContext("u", "StoreOwner", [])));
    }

    [Fact]
    public async Task UpdateFeatureFlagHandler_NormalizesListsAndWritesAuditLog()
    {
        var repo = new InMemoryFeatureFlagRepository([]);
        var userRepo = new StubUserRepository();
        var handler = new UpdateFeatureFlagHandler(repo, userRepo);

        var cmd = new UpdateFeatureFlagCommand(
            Key: "SHOPIER_EXPORT",
            Payload: new UpdateFeatureFlagDto(
                RolloutMode: "beta",
                BetaUserIds: [" u-1 ", "", "U-1", "u-2"],
                BetaShopIds: [" 53236321 ", "53236321"]),
            AdminId: "admin-1",
            AdminName: "SuperAdmin",
            RemoteIpAddress: "127.0.0.1");

        var res = await handler.Handle(cmd, CancellationToken.None);

        Assert.True(res.Success);
        var saved = await repo.GetByKeyAsync("shopier_export");
        Assert.NotNull(saved);
        Assert.Equal(FeatureFlagRolloutModes.Beta, saved!.RolloutMode);
        Assert.Equal(["u-1", "u-2"], saved.BetaUserIds);
        Assert.Equal(["53236321"], saved.BetaShopIds);
        Assert.Single(userRepo.AuditLogs);
        Assert.Equal("UpdateFeatureFlag", userRepo.AuditLogs[0].Action);
    }

    [Fact]
    public void UpdateFeatureFlagCommandValidator_RejectsInvalidMode()
    {
        var validator = new UpdateFeatureFlagCommandValidator();
        var result = validator.Validate(new UpdateFeatureFlagCommand(
            "shopier_export",
            new UpdateFeatureFlagDto("UnknownMode"),
            "admin",
            "Admin",
            null));

        Assert.False(result.IsValid);
    }

    private static FeatureFlagDto BuildFlag(
        string key,
        string mode,
        IReadOnlyList<string>? betaUsers = null,
        IReadOnlyList<string>? betaShops = null) => new(
            key,
            key,
            "Integrations",
            string.Empty,
            mode,
            betaUsers ?? [],
            betaShops ?? [],
            "system",
            DateTimeOffset.UtcNow);

    private sealed class InMemoryFeatureFlagRepository : IFeatureFlagRepository
    {
        private readonly Dictionary<string, FeatureFlagDto> _store = new(StringComparer.OrdinalIgnoreCase);

        public InMemoryFeatureFlagRepository(IEnumerable<FeatureFlagDto> seed)
        {
            foreach (var f in seed) _store[f.Key] = f;
        }

        public Task<IReadOnlyList<FeatureFlagDto>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<FeatureFlagDto>>([.. _store.Values]);

        public Task<FeatureFlagDto?> GetByKeyAsync(string key, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.TryGetValue(key, out var f) ? f : null);

        public Task<FeatureFlagDto> UpsertAsync(
            string key, string rolloutMode, IReadOnlyList<string> betaUserIds,
            IReadOnlyList<string> betaShopIds, string updatedBy, CancellationToken cancellationToken = default)
        {
            var dto = new FeatureFlagDto(key, key, "Integrations", string.Empty, rolloutMode, betaUserIds, betaShopIds, updatedBy, DateTimeOffset.UtcNow);
            _store[key] = dto;
            return Task.FromResult(dto);
        }
    }

    private sealed class StubUserRepository : IUserRepository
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
