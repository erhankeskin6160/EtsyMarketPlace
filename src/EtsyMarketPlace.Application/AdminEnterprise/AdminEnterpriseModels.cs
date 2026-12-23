namespace EtsyMarketPlace.Application.AdminEnterprise;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public static class SupportTicketStatuses
{
    public const string Open = "Open";
    public const string InProgress = "InProgress";
    public const string Resolved = "Resolved";

    public static readonly string[] All = [Open, InProgress, Resolved];

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        Array.Exists(All, s => string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Normalize(string? status)
    {
        foreach (var s in All)
        {
            if (string.Equals(s, status?.Trim(), StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return Open;
    }
}

public sealed record SystemGovernanceDto(
    bool MaintenanceModeEnabled,
    string MaintenanceMessage,
    bool AnnouncementEnabled,
    string AnnouncementMessage,
    string AnnouncementSeverity,
    DateTimeOffset? AnnouncementStartsAt,
    DateTimeOffset? AnnouncementEndsAt,
    string UpdatedBy,
    DateTimeOffset UpdatedAt);

public sealed record SaveSystemGovernanceDto(
    bool MaintenanceModeEnabled,
    string? MaintenanceMessage,
    bool AnnouncementEnabled,
    string? AnnouncementMessage,
    string? AnnouncementSeverity,
    DateTimeOffset? AnnouncementStartsAt,
    DateTimeOffset? AnnouncementEndsAt);

public sealed record PublicSystemStateDto(
    bool MaintenanceModeEnabled,
    string MaintenanceMessage,
    bool ShowAnnouncement,
    string AnnouncementMessage,
    string AnnouncementSeverity,
    DateTimeOffset? AnnouncementEndsAt);

public sealed record ImpersonationContextDto(
    string UserId,
    string Username,
    string Email,
    string Role,
    IReadOnlyList<string> AssignedShopIds,
    string? SubscriptionPlanId,
    int MonthlyAiTokenQuota,
    bool ReadOnly,
    DateTimeOffset StartedAt);

public sealed record SupportTicketDto(
    string Id,
    string UserId,
    string Username,
    string ShopId,
    string PageRoute,
    string Category,
    string Subject,
    string Message,
    string Status,
    string? AdminNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateSupportTicketDto(
    string? ShopId,
    string? PageRoute,
    string Category,
    string Subject,
    string Message);

public sealed record UpdateSupportTicketStatusDto(
    string Status,
    string? AdminNote);

public interface ISystemGovernanceStore
{
    Task<SystemGovernanceDto> GetAsync(CancellationToken cancellationToken = default);
    Task<SystemGovernanceDto> SaveAsync(
        SaveSystemGovernanceDto payload,
        string updatedBy,
        CancellationToken cancellationToken = default);
}

public interface ISupportTicketStore
{
    Task<IReadOnlyList<SupportTicketDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<SupportTicketDto> CreateAsync(SupportTicketDto ticket, CancellationToken cancellationToken = default);
    Task<SupportTicketDto?> UpdateStatusAsync(
        string ticketId,
        string status,
        string? adminNote,
        CancellationToken cancellationToken = default);
}

public interface ISessionRevocationService
{
    DateTimeOffset RevokeUserSessions(string userId);
    bool IsTokenRevoked(string userId, DateTimeOffset tokenIssuedAt);
}
