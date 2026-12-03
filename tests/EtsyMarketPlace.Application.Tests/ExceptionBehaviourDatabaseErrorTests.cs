using System.Data.Common;
using EtsyMarketPlace.Application.Common.Behaviours;
using EtsyMarketPlace.Application.Common.Models;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EtsyMarketPlace.Application.Tests;

public class ExceptionBehaviourDatabaseErrorTests
{
    private sealed record DummyCommand : IRequest<ServiceResponse>;

    private sealed class FakeDbException : DbException
    {
        private readonly string? _sqlState;

        public FakeDbException(string message, string? sqlState)
            : base(message)
        {
            _sqlState = sqlState;
        }

        public override string? SqlState => _sqlState;
    }

    [Fact]
    public async Task Handle_ShouldReturn503WithPgHbaGuidance_WhenSqlStateIs28000()
    {
        var behaviour = new ExceptionBehaviour<DummyCommand, ServiceResponse>(
            NullLogger<ExceptionBehaviour<DummyCommand, ServiceResponse>>.Instance);

        var response = await behaviour.Handle(
            new DummyCommand(),
            () => throw new FakeDbException("28000: pg_hba.conf rejects connection for host \"127.0.0.1\"", "28000"),
            CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(503, response.StatusCode);
        Assert.Contains("pg_hba.conf", response.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("28000", response.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Handle_ShouldReturn503WithCredentialGuidance_WhenWrappedInnerSqlStateIs28P01()
    {
        var behaviour = new ExceptionBehaviour<DummyCommand, ServiceResponse>(
            NullLogger<ExceptionBehaviour<DummyCommand, ServiceResponse>>.Instance);

        var wrapped = new InvalidOperationException(
            "EF Core transient failure",
            new FakeDbException("28P01: password authentication failed for user \"admin\"", "28P01"));

        var response = await behaviour.Handle(
            new DummyCommand(),
            () => throw wrapped,
            CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(503, response.StatusCode);
        Assert.Contains("28P01", response.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Handle_ShouldPreserve500Response_ForGenericUnhandledExceptions()
    {
        var behaviour = new ExceptionBehaviour<DummyCommand, ServiceResponse>(
            NullLogger<ExceptionBehaviour<DummyCommand, ServiceResponse>>.Instance);

        var response = await behaviour.Handle(
            new DummyCommand(),
            () => throw new InvalidOperationException("Beklenmeyen iş kuralı hatası"),
            CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(500, response.StatusCode);
        Assert.Contains("Beklenmeyen iş kuralı hatası", response.Message);
    }
}
