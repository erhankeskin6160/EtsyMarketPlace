namespace EtsyMarketPlace.Infrastructure.Mcp;

using System;
using System.Collections.Concurrent;
using EtsyMarketPlace.Application.Mcp.OAuth;

public sealed class InMemoryMcpOAuthCodeStore : IMcpOAuthCodeStore
{
    private readonly ConcurrentDictionary<string, McpOAuthAuthorizationCodeEntry> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, McpOAuthRefreshTokenEntry> _refreshTokens = new(StringComparer.Ordinal);

    public void StoreAuthorizationCode(McpOAuthAuthorizationCodeEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        PruneExpired();
        _codes[entry.Code] = entry;
    }

    public McpOAuthAuthorizationCodeEntry? ConsumeAuthorizationCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        return _codes.TryRemove(code, out var entry) ? entry : null;
    }

    public void StoreRefreshToken(McpOAuthRefreshTokenEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        PruneExpired();
        _refreshTokens[entry.Token] = entry;
    }

    public McpOAuthRefreshTokenEntry? ConsumeRefreshToken(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return null;

        return _refreshTokens.TryRemove(refreshToken, out var entry) ? entry : null;
    }

    private void PruneExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _codes)
        {
            if (kv.Value.ExpiresAtUtc <= now)
                _codes.TryRemove(kv.Key, out _);
        }
        foreach (var kv in _refreshTokens)
        {
            if (kv.Value.ExpiresAtUtc <= now)
                _refreshTokens.TryRemove(kv.Key, out _);
        }
    }
}
