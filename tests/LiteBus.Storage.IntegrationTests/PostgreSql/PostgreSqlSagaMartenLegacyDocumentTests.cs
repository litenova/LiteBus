using System.Text.Json;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.Marten;

namespace LiteBus.Storage.IntegrationTests.PostgreSql;

/// <summary>
///     Verifies pre-version-2 Marten saga documents load with their legacy completion flag normalized.
/// </summary>
/// <remarks>
///     The document type lives in the Marten saga storage package, which only this integration test project
///     references, so the deserialization check sits with the other saga storage tests.
/// </remarks>
public sealed class PostgreSqlSagaMartenLegacyDocumentTests
{
    /// <summary>
    ///     Verifies a document carrying only the legacy completion flag loads as completed.
    /// </summary>
    [Fact]
    public void Deserialize_WhenDocumentHasLegacyCompletedFlagWithoutStatus_ShouldLoadAsCompleted()
    {
        const string json = """
            {
                "id": "legacy-order",
                "correlationId": "order-legacy",
                "sagaDefinitionId": "orders",
                "tenantId": "",
                "stateJson": "{\"Step\":1}",
                "version": 1,
                "isCompleted": true,
                "createdAt": "2026-01-01T00:00:00Z",
                "updatedAt": "2026-01-01T00:00:00Z"
            }
            """;

        var document = JsonSerializer.Deserialize<MartenSagaDocument>(json);

        document.Should().NotBeNull();
        document!.Status.Should().Be(SagaStatus.Running);
        document.LegacyIsCompleted.Should().BeTrue();
        document.EffectiveStatus.Should().Be(SagaStatus.Completed);
    }

    /// <summary>
    ///     Verifies a document with neither a terminal status nor the legacy flag loads as running.
    /// </summary>
    [Fact]
    public void Deserialize_WhenDocumentHasNoCompletionFact_ShouldLoadAsRunning()
    {
        const string json = """
            {
                "id": "legacy-order-running",
                "correlationId": "order-running",
                "sagaDefinitionId": "orders",
                "tenantId": "",
                "stateJson": "{\"Step\":1}",
                "version": 1,
                "isCompleted": false,
                "createdAt": "2026-01-01T00:00:00Z",
                "updatedAt": "2026-01-01T00:00:00Z"
            }
            """;

        var document = JsonSerializer.Deserialize<MartenSagaDocument>(json);

        document.Should().NotBeNull();
        document!.EffectiveStatus.Should().Be(SagaStatus.Running);
    }
}
