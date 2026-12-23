namespace EtsyMarketPlace.Application.Tests.AdminEnterprise;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminEnterprise;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Features.AdminEnterprise;
using AuthAppUser = EtsyMarketPlace.Application.Auth.AppUser;
using Xunit;

public sealed class AdminEnterpriseTests
{
    [Fact]
    public void AuditDiffFormatter_BuildsCleanBeforeAfterSummary()
    {
        var diff = AuditDiffFormatter.BuildDiff(
            ("Rol", "StoreOwner", "Admin"),
            ("Kota", 100000, 100000),
            ("Aktif", true, false));

        Assert.Contains("Rol: StoreOwner -> Admin", diff);
        Assert.Contains("Aktif: True -> False", diff);
        Assert.DoesNotContain("Kota", diff);
    }

    [Fact]
    public void EvaluatePublicState_HonorsAnnouncementTimeWindow()
    {
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        var activeGov = new SystemGovernanceDto(false, "", true, "Yeni özellik!", "success", now.AddHours(-1), now.AddHours(1), "admin", now);
        var expiredGov = activeGov with { AnnouncementEndsAt = now.AddMinutes(-5) };

        var s1 = AuditDiffFormatter.EvaluatePublicState(activeGov, now);
        var s2 = AuditDiffFormatter.EvaluatePublicState(expiredGov, now);

        Assert.True(s1.ShowAnnouncement);
        Assert.Equal("success", s1.AnnouncementSeverity);
        Assert.False(s2.ShowAnnouncement);
    }

    [Fact]
    public async Task StartReadOnlyImpersonation_ReturnsReadOnlyContextAndLogsAudit()
    {
        var user = CreateSampleUser("u-77", "seller_ali");
        var repo = new StubUserRepo(user);
        var handler = new StartReadOnlyImpersonationHandler(repo);

        var res = await handler.Handle(new StartReadOnlyImpersonationCommand("u-77", "admin-1", "SuperAdmin", "127.0.0.1"), CancellationToken.None);

        Assert.True(res.Success);
        var ctx = Assert.IsType<ImpersonationContextDto>(res.Data);
        Assert.True(ctx.ReadOnly);
        Assert.Equal("seller_ali", ctx.Username);
        Assert.Single(repo.AuditLogs);
        Assert.Equal("ReadOnlyImpersonateStart", repo.AuditLogs[0].Action);
    }

    [Fact]
    public async Task ForceLogoutUser_RevokesOldTokensAndLogsAudit()
    {
        var user = CreateSampleUser("u-77", "seller_ali");
        var repo = new StubUserRepo(user);
        var revoker = new TestRevocationService();
        var handler = new ForceLogoutUserHandler(repo, revoker);

        var issuedBefore = DateTimeOffset.UtcNow.AddMinutes(-10);
        var res = await handler.Handle(new ForceLogoutUserCommand("u-77", "admin-1", "SuperAdmin", "127.0.0.1"), CancellationToken.None);

        Assert.True(res.Success);
        Assert.True(revoker.IsTokenRevoked("u-77", issuedBefore));
        Assert.Single(repo.AuditLogs);
        Assert.Equal("ForceLogoutUser", repo.AuditLogs[0].Action);
    }

    [Fact]
    public async Task SupportTicketFlow_CreatesAndUpdatesTicketStatus()
    {
        var store = new InMemoryTicketStore();
        var repo = new StubUserRepo();
        var createHandler = new CreateSupportTicketHandler(store);
        var updateHandler = new UpdateSupportTicketStatusHandler(store, repo);

        var createdRes = await createHandler.Handle(
            new CreateSupportTicketCommand("u-1", "ali", new CreateSupportTicketDto("53236321", "/orders", "Hata", "Etiket açılmıyor", "PDF boş geliyor.")),
            CancellationToken.None);

        Assert.True(createdRes.Success);
        var ticket = Assert.IsType<SupportTicketDto>(createdRes.Data);
        Assert.Equal(SupportTicketStatuses.Open, ticket.Status);

        var updatedRes = await updateHandler.Handle(
            new UpdateSupportTicketStatusCommand(ticket.Id, new UpdateSupportTicketStatusDto("Resolved", "Düzeltildi."), "a1", "Admin", "127.0.0.1"),
            CancellationToken.None);

        Assert.True(updatedRes.Success);
        var updated = Assert.IsType<SupportTicketDto>(updatedRes.Data);
        Assert.Equal(SupportTicketStatuses.Resolved, updated.Status);
        Assert.Single(repo.AuditLogs);
    }

    private static AuthAppUser CreateSampleUser(string id, string username) => new(
        id, username, $"{username}@example.com", "h", "s", "StoreOwner", ["53236321"], 500_000, 1000, true, DateTimeOffset.UtcNow, null, "pro");

    private sealed class TestRevocationService : ISessionRevocationService
    {
        private readonly Dictionary<string, DateTimeOffset> _map = new(StringComparer.OrdinalIgnoreCase);
        public DateTimeOffset RevokeUserSessions(string userId) { var now = DateTimeOffset.UtcNow; _map[userId] = now; return now; }
        public bool IsTokenRevoked(string userId, DateTimeOffset tokenIssuedAt) => _map.TryGetValue(userId, out var t) && tokenIssuedAt < t;
    }

    private sealed class InMemoryTicketStore : ISupportTicketStore
    {
        private readonly List<SupportTicketDto> _tickets = [];
        public Task<IReadOnlyList<SupportTicketDto>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupportTicketDto>>(_tickets);
        public Task<SupportTicketDto> CreateAsync(SupportTicketDto ticket, CancellationToken ct = default) { _tickets.Add(ticket); return Task.FromResult(ticket); }
        public Task<SupportTicketDto?> UpdateStatusAsync(string ticketId, string status, string? adminNote, CancellationToken ct = default)
        {
            var idx = _tickets.FindIndex(t => t.Id == ticketId);
            if (idx < 0) return Task.FromResult<SupportTicketDto?>(null);
            _tickets[idx] = _tickets[idx] with { Status = status, AdminNote = adminNote };
            return Task.FromResult<SupportTicketDto?>(_tickets[idx]);
        }
    }

    private sealed class StubUserRepo(params AuthAppUser[] users) : IUserRepository
    {
        private readonly Dictionary<string, AuthAppUser> _users = BuildMap(users);
        public List<AuditLogEntry> AuditLogs { get; } = [];
        private static Dictionary<string, AuthAppUser> BuildMap(AuthAppUser[] list)
        {
            var d = new Dictionary<string, AuthAppUser>(StringComparer.OrdinalIgnoreCase);
            foreach (var u in list) d[u.Id] = u;
            return d;
        }
        public Task<AuthAppUser?> GetByIdAsync(string id, CancellationToken ct = default) => Task.FromResult(_users.TryGetValue(id, out var u) ? u : null);
        public Task<AuthAppUser?> GetByUsernameOrEmailAsync(string identifier, CancellationToken ct = default) => Task.FromResult<AuthAppUser?>(null);
        public Task<IReadOnlyList<AuthAppUser>> GetAllUsersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AuthAppUser>>([.. _users.Values]);
        public Task CreateUserAsync(AuthAppUser user, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateUserAsync(AuthAppUser user, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdatePasswordAsync(string id, string hash, string salt, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateLastLoginAsync(string id, DateTimeOffset lastLoginAt, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAuditLogAsync(AuditLogEntry entry, CancellationToken ct = default) { AuditLogs.Add(entry); return Task.CompletedTask; }
        public Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int limit = 100, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AuditLogEntry>>(AuditLogs);
    }
}
