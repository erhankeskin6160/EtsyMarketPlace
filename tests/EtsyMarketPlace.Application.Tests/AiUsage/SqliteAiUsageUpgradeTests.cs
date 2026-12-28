namespace EtsyMarketPlace.Application.Tests.AiUsage;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Infrastructure.AiUsage;
using Microsoft.Data.Sqlite;
using Xunit;

public sealed class SqliteAiUsageUpgradeTests : IDisposable
{
    private readonly string _tempDbPath = Path.Combine(
        Path.GetTempPath(),
        $"ai-usage-upgrade-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        try
        {
            if (File.Exists(_tempDbPath))
                File.Delete(_tempDbPath);
        }
        catch
        {
            // Ignore cleanup lock in temp folder
        }
    }

    [Fact]
    public async Task InitializeAsync_UpgradesLegacyTableWithoutNewTelemetryColumns_AndPersistsNewFields()
    {
        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = _tempDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        await using (var conn = new SqliteConnection(connStr))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE ai_usage_history (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    created_at TEXT NOT NULL,
                    module_name TEXT NOT NULL DEFAULT '',
                    provider TEXT NOT NULL DEFAULT '',
                    model_name TEXT NOT NULL DEFAULT '',
                    prompt_tokens INTEGER NOT NULL DEFAULT 0,
                    completion_tokens INTEGER NOT NULL DEFAULT 0,
                    total_tokens INTEGER NOT NULL DEFAULT 0,
                    cost_usd REAL NOT NULL DEFAULT 0,
                    cost_try REAL NOT NULL DEFAULT 0,
                    status TEXT NOT NULL DEFAULT 'Başarılı',
                    note TEXT
                );
                INSERT INTO ai_usage_history (
                    created_at, module_name, provider, model_name,
                    prompt_tokens, completion_tokens, total_tokens,
                    cost_usd, cost_try, status, note
                )
                VALUES (
                    '2026-01-01T10:00:00+00:00', 'Legacy Module', 'Gemini', 'gemini-2.5-flash',
                    100, 50, 150, 0.001, 0.04, 'Başarılı', 'legacy-row'
                );
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var repo = new SqliteAiUsageRepository(_tempDbPath);

        // SaveUsageAsync triggers EnsureInitializedAsync -> PRAGMA table_info + ALTER TABLE
        var saved = await repo.SaveUsageAsync(new AiUsageRecord
        {
            Timestamp = DateTimeOffset.UtcNow,
            ModuleName = "AI Gateway",
            Provider = "DeepSeek",
            ModelName = "deepseek-reasoner",
            PromptTokens = 500,
            CompletionTokens = 200,
            TotalTokens = 700,
            EstimatedCostUsd = 0.0007m,
            EstimatedCostTry = 0.028m,
            Status = "Başarılı",
            PromptTemplateVersion = "copilot-v2",
            LatencyMs = 345,
            RepairIterations = 2
        });

        Assert.True(saved.Id > 1);

        var history = await repo.GetHistoryAsync(limit: 10);
        Assert.Equal(2, history.Count);

        var upgradedRow = history.First(r => r.ModuleName == "AI Gateway");
        Assert.Equal("copilot-v2", upgradedRow.PromptTemplateVersion);
        Assert.Equal(345L, upgradedRow.LatencyMs);
        Assert.Equal(2, upgradedRow.RepairIterations);

        var legacyRow = history.First(r => r.ModuleName == "Legacy Module");
        Assert.Equal(string.Empty, legacyRow.PromptTemplateVersion);
        Assert.Equal(0L, legacyRow.LatencyMs);
        Assert.Equal(0, legacyRow.RepairIterations);
    }

    [Fact]
    public async Task ConcurrentSaveAndQuery_BeforeExplicitInitialize_SynchronizesSafelyViaSemaphoreSlim()
    {
        var repo = new SqliteAiUsageRepository(_tempDbPath);

        var tasks = Enumerable.Range(0, 12).Select(async i =>
        {
            await repo.SaveUsageAsync(new AiUsageRecord
            {
                Timestamp = DateTimeOffset.UtcNow.AddSeconds(i),
                ModuleName = $"Worker-{i}",
                Provider = "Gemini",
                ModelName = "gemini-2.5-flash",
                PromptTokens = 100,
                CompletionTokens = 50,
                TotalTokens = 150,
                EstimatedCostUsd = 0.0002m,
                EstimatedCostTry = 0.008m,
                Status = "Başarılı",
                PromptTemplateVersion = "v1.0",
                LatencyMs = 10 + i,
                RepairIterations = 0
            });
        });

        await Task.WhenAll(tasks);

        var stats = await repo.GetSummaryStatsAsync();
        Assert.Equal(12, stats.TotalRequests);
        Assert.Equal(12, stats.SuccessfulRequests);
    }
}
