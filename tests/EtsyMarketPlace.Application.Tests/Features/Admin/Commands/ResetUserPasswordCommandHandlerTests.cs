namespace EtsyMarketPlace.Application.Tests.Features.Admin.Commands;

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Features.Admin.Commands.ResetUserPassword;
using Xunit;

public class ResetUserPasswordCommandHandlerTests
{
    private sealed class FakeUserRepository : IUserRepository
    {
        public Dictionary<string, AppUser> Users { get; } = new(StringComparer.Ordinal);
        public (string Id, string Hash, string Salt)? LastUpdatedPassword { get; private set; }
        public List<AuditLogEntry> AuditLogs { get; } = new();

        public Task<AppUser?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.TryGetValue(id, out var user) ? user : null);

        public Task<AppUser?> GetByUsernameOrEmailAsync(string identifier, CancellationToken cancellationToken = default)
            => Task.FromResult<AppUser?>(null);

        public Task<IReadOnlyList<AppUser>> GetAllUsersAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AppUser>>(new List<AppUser>(Users.Values));

        public Task CreateUserAsync(AppUser user, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateUserAsync(AppUser user, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdatePasswordAsync(string id, string passwordHash, string passwordSalt, CancellationToken cancellationToken = default)
        {
            LastUpdatedPassword = (id, passwordHash, passwordSalt);
            return Task.CompletedTask;
        }

        public Task UpdateLastLoginAsync(string id, DateTimeOffset lastLoginAt, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task AddAuditLogAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
        {
            AuditLogs.Add(entry);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int limit = 100, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AuditLogEntry>>(AuditLogs);
    }

    private sealed class FakeIdentityAuthService : IIdentityAuthService
    {
        public (string UserId, string NewPassword)? LastResetCall { get; private set; }
        public IdentityOperationResult<bool> NextResetResult { get; set; } = IdentityOperationResult<bool>.Ok(true);

        public Task<IdentityOperationResult<AppUser>> AuthenticateAsync(string usernameOrEmail, string password, string? remoteIpAddress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(IdentityOperationResult<AppUser>.Fail("unused", HttpStatusCode.Unauthorized));

        public Task<IdentityOperationResult<AppUser>> RegisterAsync(string username, string email, string password, string? shopId, CancellationToken cancellationToken = default)
            => Task.FromResult(IdentityOperationResult<AppUser>.Fail("unused", HttpStatusCode.BadRequest));

        public Task<bool> LogoutAsync(string userId, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<IdentityOperationResult<bool>> ResetPasswordAsync(string userId, string newPassword, CancellationToken cancellationToken = default)
        {
            LastResetCall = (userId, newPassword);
            return Task.FromResult(NextResetResult);
        }

        public Task<bool> ValidateSecurityStampAsync(string userId, string? securityStamp, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public void InvalidateSecurityStampCache(string userId) { }
    }

    private static AppUser CreateSampleUser(string id = "u-1") =>
        new(id, "admin", "admin@etsymarketplace.local", "oldHash", "oldSalt", "Admin", new List<string> { "53236321" }, 1_000_000, 0, true, DateTimeOffset.UtcNow, null);

    [Fact]
    public async Task Handle_ShortPassword_ReturnsBadRequest()
    {
        var repo = new FakeUserRepository();
        var handler = new ResetUserPasswordCommandHandler(repo);

        var res = await handler.Handle(new ResetUserPasswordCommandRequest { Id = "u-1", NewPassword = "123" }, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Handle_UserNotFound_ReturnsNotFound()
    {
        var repo = new FakeUserRepository();
        var handler = new ResetUserPasswordCommandHandler(repo);

        var res = await handler.Handle(new ResetUserPasswordCommandRequest { Id = "missing", NewPassword = "StrongPass123!" }, CancellationToken.None);

        Assert.False(res.Success);
        Assert.Equal((int)HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Handle_WithIdentityService_ResetsPasswordAndWritesAuditLog()
    {
        var repo = new FakeUserRepository();
        repo.Users["u-1"] = CreateSampleUser("u-1");
        var identity = new FakeIdentityAuthService();
        var handler = new ResetUserPasswordCommandHandler(repo, identity);

        var res = await handler.Handle(new ResetUserPasswordCommandRequest
        {
            Id = "u-1",
            NewPassword = "NewStrongPassword123!",
            AdminId = "admin",
            AdminName = "Admin"
        }, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(("u-1", "NewStrongPassword123!"), identity.LastResetCall);
        Assert.Null(repo.LastUpdatedPassword);
        Assert.Single(repo.AuditLogs);
        Assert.Equal("ResetUserPassword", repo.AuditLogs[0].Action);
    }

    [Fact]
    public async Task Handle_WithoutIdentityService_HashesAndUpdatesRepositoryPassword()
    {
        var repo = new FakeUserRepository();
        repo.Users["u-1"] = CreateSampleUser("u-1");
        var handler = new ResetUserPasswordCommandHandler(repo, identityAuthService: null);

        var res = await handler.Handle(new ResetUserPasswordCommandRequest
        {
            Id = "u-1",
            NewPassword = "FallbackPassword123!"
        }, CancellationToken.None);

        Assert.True(res.Success);
        Assert.NotNull(repo.LastUpdatedPassword);
        Assert.Equal("u-1", repo.LastUpdatedPassword!.Value.Id);
        Assert.True(PasswordHasher.VerifyPassword("FallbackPassword123!", repo.LastUpdatedPassword!.Value.Hash, repo.LastUpdatedPassword!.Value.Salt));
        Assert.Single(repo.AuditLogs);
    }
}
