namespace EtsyMarketPlace.Application.AdminEnterprise;

using System;
using System.Collections.Generic;
using System.Linq;

public static class AuditDiffFormatter
{
    public static string BuildDiff(params (string Field, object? Before, object? After)[] changes)
    {
        var diffs = new List<string>();
        foreach (var (field, before, after) in changes)
        {
            var b = FormatValue(before);
            var a = FormatValue(after);
            if (!string.Equals(b, a, StringComparison.Ordinal))
            {
                diffs.Add($"{field}: {b} -> {a}");
            }
        }

        return diffs.Count == 0 ? "Değişiklik yok" : string.Join(" | ", diffs);
    }

    public static PublicSystemStateDto EvaluatePublicState(SystemGovernanceDto governance, DateTimeOffset utcNow)
    {
        var withinStart = !governance.AnnouncementStartsAt.HasValue || utcNow >= governance.AnnouncementStartsAt.Value.ToUniversalTime();
        var withinEnd = !governance.AnnouncementEndsAt.HasValue || utcNow <= governance.AnnouncementEndsAt.Value.ToUniversalTime();
        var showAnnouncement = governance.AnnouncementEnabled
            && !string.IsNullOrWhiteSpace(governance.AnnouncementMessage)
            && withinStart
            && withinEnd;

        var severity = NormalizeSeverity(governance.AnnouncementSeverity);

        return new PublicSystemStateDto(
            MaintenanceModeEnabled: governance.MaintenanceModeEnabled,
            MaintenanceMessage: string.IsNullOrWhiteSpace(governance.MaintenanceMessage)
                ? "Sistem planlı bakım çalışması nedeniyle kısa süreliğine güncellenmektedir."
                : governance.MaintenanceMessage.Trim(),
            ShowAnnouncement: showAnnouncement,
            AnnouncementMessage: showAnnouncement ? governance.AnnouncementMessage.Trim() : string.Empty,
            AnnouncementSeverity: severity,
            AnnouncementEndsAt: governance.AnnouncementEndsAt);
    }

    public static string NormalizeSeverity(string? severity)
    {
        return severity?.Trim().ToLowerInvariant() switch
        {
            "warning" => "warning",
            "success" => "success",
            "danger" or "error" => "danger",
            _ => "info"
        };
    }

    private static string FormatValue(object? val)
    {
        if (val is null) return "(boş)";
        if (val is IEnumerable<string> list)
        {
            var joined = string.Join(",", list);
            return string.IsNullOrEmpty(joined) ? "[]" : $"[{joined}]";
        }
        return val.ToString() ?? string.Empty;
    }
}
