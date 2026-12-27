namespace EtsyMarketPlace.Application.Tests.Mcp;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Mcp.Media;
using EtsyMarketPlace.Domain.ShopVault.Interfaces;
using EtsyMarketPlace.Infrastructure.Mcp;
using Xunit;

public sealed class McpMediaStagingServiceTests
{
    private static readonly Regex UrlRegex = new(
        @"^https://5-180-81-148\.sslip\.io/api/v1/etsy/mcp/media/[a-f0-9]{32}\.(jpg|png|webp)$",
        RegexOptions.Compiled);

    [Fact]
    public async Task StageImagesAsync_SanitizesWithExifStripper_AndReturnsValidHttpsUrls()
    {
        var storage = new InMemoryMediaStorage();
        var stripper = new FakeExifStripper();
        var sut = new McpMediaStagingService(storage, new McpMediaOptions(), stripper);

        var inputs = new[]
        {
            new McpStagedImageInput("front.jpg", "image/jpeg", new byte[] { 1, 2, 3, 4 }, 1),
            new McpStagedImageInput("side.webp", "image/webp", new byte[] { 5, 6, 7 }, 2)
        };

        var result = await sut.StageImagesAsync(inputs, "https://5-180-81-148.sslip.io");

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal(2, stripper.CallCount);
        Assert.True(storage.PruneCalled);
        Assert.All(result.Items, item =>
        {
            Assert.True(item.ExifStripped);
            Assert.Matches(UrlRegex, item.Url);
        });
        Assert.Equal(1, result.Items[0].Rank);
        Assert.Equal(2, result.Items[1].Rank);
    }

    [Theory]
    [InlineData("evil.svg", "image/svg+xml")]
    [InlineData("payload.exe", "application/octet-stream")]
    [InlineData("page.html", "text/html")]
    public async Task StageImagesAsync_RejectsDisallowedFileTypes(string fileName, string contentType)
    {
        var sut = new McpMediaStagingService(new InMemoryMediaStorage(), new McpMediaOptions());

        var result = await sut.StageImagesAsync(
            new[] { new McpStagedImageInput(fileName, contentType, new byte[] { 1, 2 }, 1) },
            "https://5-180-81-148.sslip.io");

        Assert.False(result.Succeeded);
        Assert.Contains("Desteklenmeyen dosya türü", result.ErrorMessage);
    }

    [Fact]
    public async Task StageImagesAsync_RejectsOversizedFile()
    {
        var options = new McpMediaOptions { MaxFileSizeBytes = 1024 };
        var sut = new McpMediaStagingService(new InMemoryMediaStorage(), options);

        var result = await sut.StageImagesAsync(
            new[] { new McpStagedImageInput("big.jpg", "image/jpeg", new byte[2048], 1) },
            "https://5-180-81-148.sslip.io");

        Assert.False(result.Succeeded);
        Assert.Contains("limiti aştı", result.ErrorMessage);
    }

    [Fact]
    public async Task StageImagesAsync_RejectsMoreThanMaxFilesPerRequest()
    {
        var sut = new McpMediaStagingService(new InMemoryMediaStorage(), new McpMediaOptions { MaxFilesPerRequest = 2 });
        var inputs = new[]
        {
            new McpStagedImageInput("1.jpg", "image/jpeg", new byte[] { 1 }, 1),
            new McpStagedImageInput("2.jpg", "image/jpeg", new byte[] { 2 }, 2),
            new McpStagedImageInput("3.jpg", "image/jpeg", new byte[] { 3 }, 3)
        };

        var result = await sut.StageImagesAsync(inputs, "https://5-180-81-148.sslip.io");

        Assert.False(result.Succeeded);
        Assert.Contains("en fazla 2", result.ErrorMessage);
    }

    [Theory]
    [InlineData("../../appsettings.json")]
    [InlineData("not-a-valid-token.jpg")]
    [InlineData("0123456789abcdef0123456789abcdef.svg")]
    public async Task GetImageAsync_RejectsPathTraversalAndInvalidTokens(string badName)
    {
        var sut = new McpMediaStagingService(new InMemoryMediaStorage(), new McpMediaOptions());

        var stored = await sut.GetImageAsync(badName);

        Assert.Null(stored);
    }

    [Fact]
    public async Task FileSystemMcpMediaStorage_SavesReadsAndPrunesExpiredFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mcp_media_test_{Guid.NewGuid():N}");
        try
        {
            var storage = new FileSystemMcpMediaStorage(new McpMediaOptions { StorageDirectory = tempDir });
            var validName = "0123456789abcdef0123456789abcdef.png";

            await storage.SaveAsync(validName, new byte[] { 10, 20, 30 });
            using (var stream = await storage.OpenReadAsync(validName))
            {
                Assert.NotNull(stream);
                using var ms = new MemoryStream();
                await stream!.CopyToAsync(ms);
                Assert.Equal(new byte[] { 10, 20, 30 }, ms.ToArray());
            }

            // Gecmise yaslandirip TTL temizligini dogrula
            File.SetLastWriteTimeUtc(Path.Combine(tempDir, validName), DateTime.UtcNow.AddHours(-25));
            var pruned = await storage.PruneExpiredAsync(TimeSpan.FromHours(24));
            Assert.Equal(1, pruned);
            Assert.Null(await storage.OpenReadAsync(validName));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class FakeExifStripper : IExifStripper
    {
        public int CallCount { get; private set; }

        public byte[] ProcessImage(byte[] inputBytes, bool stripExif = true, bool permutateHash = true)
        {
            CallCount++;
            return inputBytes;
        }
    }

    private sealed class InMemoryMediaStorage : IMcpMediaStorage
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
        public bool PruneCalled { get; private set; }

        public Task SaveAsync(string fileName, byte[] data, CancellationToken cancellationToken = default)
        {
            _files[fileName] = data;
            return Task.CompletedTask;
        }

        public Task<Stream?> OpenReadAsync(string fileName, CancellationToken cancellationToken = default)
        {
            if (!_files.TryGetValue(fileName, out var bytes))
                return Task.FromResult<Stream?>(null);

            return Task.FromResult<Stream?>(new MemoryStream(bytes));
        }

        public Task<int> PruneExpiredAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
        {
            PruneCalled = true;
            return Task.FromResult(0);
        }
    }
}
