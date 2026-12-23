namespace EtsyMarketPlace.Application.Tests.Admin;

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Features.Admin.Commands.ResetUserPassword;
using EtsyMarketPlace.Application.Features.Admin.Commands.UpdateUser;
using EtsyMarketPlace.Application.Features.Admin.Validators;
using Xunit;

public sealed class AdminUserManagementTests
{
    [Fact]
    public async Task UpdateUserHandler_NormalizesAndDeduplicatesShopIds_AndWritesAuditLog()
    {
        var user = CreateSampleUser("u-1", "erhan");
        var repo = new InMemoryUserRepository(user);
        var handler = new UpdateUserCommandHandler(repo);

        var cmd = new UpdateUserCommandRequest
        {
            Id = "u-1",
            AdminId = "admin-1",
            AdminName = "SuperAdmin",
            RemoteIpAddress = "127.0.0.1",
            Request = new UpdateUserRequest(
                Email: "  ERHAN@Example.com ",
                Role: "StoreOwner",
                AssignedShopIds: [" 53236321 ", "", "54891234", "53236321", "   "],
                MonthlyAiTokenQuota: 500_000,
                IsActive: true,
                SubscriptionPlanId: "pro")
        };

        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(repo.LastUpdatedUser);
        Assert.Equal("erhan@example.com", repo.LastUpdatedUser!.Email);
        Assert.Equal(["53236321", "54891234"], repo.LastUpdatedUser.AssignedShopIds);
        Assert.Equal(500_000, repo.LastUpdatedUser.MonthlyAiTokenQuota);
        Assert.Single(repo.AuditLogs);
        Assert.Equal("UpdateUser", repo.AuditLogs[0].Action);
        Assert.Contains("Mağaza: 2", repo.AuditLogs[0].Details);
    }

    [Fact]
    public async Task UpdateUserHandler_ReturnsNotFound_WhenUserMissing()
    {
        var repo = new InMemoryUserRepository();
        var handler = new UpdateUserCommandHandler(repo);

        var result = await handler.Handle(new UpdateUserCommandRequest
        {
            Id = "missing",
            Request = new UpdateUserRequest("a@b.com", "StoreOwner", [], 1000, true)
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal((int)HttpStatusCode.NotFound, result.StatusCode);
    }

    [Fact]
    public async Task ResetPasswordHandler_RejectsShortPassword()
    {
        var repo = new InMemoryUserRepository(CreateSampleUser("u-1", "erhan"));
        var handler = new ResetUserPasswordCommandHandler(repo);

        var result = await handler.Handle(new ResetUserPasswordCommandRequest
        {
            Id = "u-1",
            NewPassword = "123"
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Empty(repo.AuditLogs);
    }

    [Fact]
    public async Task ResetPasswordHandler_UpdatesPasswordAndLogsAudit()
    {
        var repo = new InMemoryUserRepository(CreateSampleUser("u-1", "erhan"));
        var handler = new ResetUserPasswordCommandHandler(repo);

        var result = await handler.Handle(new ResetUserPasswordCommandRequest
        {
            Id = "u-1",
            NewPassword = "StrongPassword!2026",
            AdminId = "admin-1",
            AdminName = "SuperAdmin"
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(repo.PasswordUpdated);
        Assert.Single(repo.AuditLogs);
        Assert.Equal("ResetUserPassword", repo.AuditLogs[0].Action);
    }

    [Fact]
    public void Validators_CatchInvalidRoleAndShortPassword()
    {
        var updateValidator = new UpdateUserCommandValidator();
        var badUpdate = updateValidator.Validate(new UpdateUserCommandRequest
        {
            Id = "u-1",
            Request = new UpdateUserRequest("not-an-email", "HackerRole", [], -5, true)
        });
        Assert.False(badUpdate.IsValid);

        var pwdValidator = new ResetUserPasswordCommandValidator();
        var badPwd = pwdValidator.Validate(new ResetUserPasswordCommandRequest { Id = "u-1", NewPassword = "abc" });
        Assert.False(badPwd.IsValid);
    }

    private static AppUser CreateSampleUser(string id, string username) => new(
        Id: id,
        Username: username,
        Email: $"{username}@example.com",
        PasswordHash: "hash",
        PasswordSalt: "salt",
        Role: "StoreOwner",
        AssignedShopIds: ["53236321"],
        MonthlyAiTokenQuota: 100_000,
        UsedAiTokens: 1000,
        IsActive: true,
        CreatedAt: DateTimeOffset.UtcNow,
        LastLoginAt: null,
        SubscriptionPlanId: "starter");

    private sealed class InMemoryUserRepository : IUserRepository
    {
        private readonly Dictionary<string, AppUser> _users = new(StringComparer.OrdinalIgnoreCase);
        public AppUser? LastUpdatedUser { get; private set; }
        public bool PasswordUpdated { get; private set; }
        public List<AuditLogEntry> AuditLogs { get; } = [];

        public InMemoryUserRepository(params AppUser[] initial)
        {
            foreach (var u in initial) _users[u.Id] = u;
        }

        public Task<AppUser?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult(_users.TryGetValue(id, out var u) ? u : null);

        public Task<AppUser?> GetByUsernameOrEmailAsync(string identifier, CancellationToken cancellationToken = default)
            => Task.FromResult<AppUser?>(null);

        public Task<IReadOnlyList<AppUser>> GetAllUsersAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AppUser>>([.. _users.Values]);

        public Task CreateUserAsync(AppUser user, CancellationToken cancellationToken = default)
        {
            _users[user.Id] = user;
            return Task.CompletedTask;
        }

        public Task UpdateUserAsync(AppUser user, CancellationToken cancellationToken = default)
        {
            _users[user.Id] = user;
            LastUpdatedUser = user;
            return Task.CompletedTask;
        }

        public Task UpdatePasswordAsync(string id, string passwordHash, string passwordSalt, CancellationToken cancellationToken = default)
        {
            PasswordUpdated = true;
            return Task.CompletedTask;
        }

        public Task UpdateLastLoginAsync(string id, DateTimeOffset lastLoginAt, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task AddAuditLogAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
        {
            AuditLogs.Add(entry);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int limit = 100, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AuditLogEntry>>(AuditLogs);
    }
}
