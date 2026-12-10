using LiteBus.Saga.Abstractions;

namespace LiteBus.Storage.Testing;

/// <summary>
///     Shared contract tests for saga store implementations.
/// </summary>
/// <remarks>
///     Derived classes provide stores isolated for each test case and serialize the base's small state object without
///     replacing its workflow step.
/// </remarks>
public abstract class SagaStoreContractTests
{
    /// <summary>
    ///     Creates a saga store isolated for one test case.
    /// </summary>
    /// <returns>The store under test, starting empty.</returns>
    protected abstract ISagaStore CreateStore();

    /// <summary>
    ///     Verifies that saving a new saga persists its state and initial optimistic concurrency version.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAsync_WhenSagaIsNew_ShouldPersistStateAndInitialVersion()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-1");

            (await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
            await SaveNewAsync(store, correlation, 1).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            loaded.Should().NotBeNull();
            loaded!.Correlation.Should().Be(correlation);
            loaded.State.Step.Should().Be(1);
            loaded.Version.Should().Be(1);
            loaded.IsCompleted.Should().BeFalse();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that the same correlation identifier can hold independent unscoped and tenant-scoped sagas.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAsync_WhenCorrelationRepeatsAcrossTenants_ShouldKeepRowsIsolated()
    {
        var store = CreateStore();
        try
        {
            var unscoped = CreateCorrelation("order-42", tenantId: null);
            var tenantA = CreateCorrelation("order-42", tenantId: "tenant-a");
            var tenantB = CreateCorrelation("order-42", tenantId: "tenant-b");

            await SaveNewAsync(store, unscoped, 1).ConfigureAwait(false);
            await SaveNewAsync(store, tenantA, 2).ConfigureAwait(false);
            await SaveNewAsync(store, tenantB, 3).ConfigureAwait(false);

            var loadedUnscoped = await store.LoadAsync<TestSagaState>(unscoped, CancellationToken.None).ConfigureAwait(false);
            var loadedTenantA = await store.LoadAsync<TestSagaState>(tenantA, CancellationToken.None).ConfigureAwait(false);
            var loadedTenantB = await store.LoadAsync<TestSagaState>(tenantB, CancellationToken.None).ConfigureAwait(false);
            var allTenants = await store.QueryAsync(new SagaQueryFilter
            {
                SagaDefinitionId = "orders",
                CorrelationId = "order-42",
                Take = 10
            }, CancellationToken.None).ConfigureAwait(false);

            loadedUnscoped!.State.Step.Should().Be(1);
            loadedTenantA!.State.Step.Should().Be(2);
            loadedTenantB!.State.Step.Should().Be(3);
            allTenants.Select(summary => summary.Correlation).Should().BeEquivalentTo([unscoped, tenantA, tenantB]);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that null and empty tenant identifiers address the same unscoped saga row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAsync_WhenTenantIsEmpty_ShouldUseTheUnscopedRow()
    {
        var store = CreateStore();
        try
        {
            var unscoped = CreateCorrelation("order-normalized", tenantId: null);
            var emptyTenant = CreateCorrelation("order-normalized", tenantId: string.Empty);

            await SaveNewAsync(store, unscoped, 1).ConfigureAwait(false);

            var loadedWithEmptyTenant = await store.LoadAsync<TestSagaState>(
                emptyTenant,
                CancellationToken.None).ConfigureAwait(false);
            loadedWithEmptyTenant.Should().NotBeNull();
            loadedWithEmptyTenant!.State.Step.Should().Be(1);
            loadedWithEmptyTenant.Version.Should().Be(1);

            await store.SaveAsync(SagaSaveItem<TestSagaState>.From(
                emptyTenant,
                new TestSagaState { Step = 2 },
                loadedWithEmptyTenant.Version), CancellationToken.None).ConfigureAwait(false);

            var loadedUnscoped = await store.LoadAsync<TestSagaState>(unscoped, CancellationToken.None).ConfigureAwait(false);
            var unscopedRows = await store.QueryAsync(new SagaQueryFilter
            {
                TenantId = string.Empty,
                Take = 10
            }, CancellationToken.None).ConfigureAwait(false);

            loadedUnscoped!.State.Step.Should().Be(2);
            loadedUnscoped.Version.Should().Be(2);
            unscopedRows.Should().ContainSingle();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a stale save is rejected and leaves the committed state unchanged.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAsync_WhenExpectedVersionIsStale_ShouldThrowConcurrencyException()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-concurrency");
            await SaveNewAsync(store, correlation, 1).ConfigureAwait(false);

            var staleSave = () => store.SaveAsync(SagaSaveItem<TestSagaState>.From(
                correlation,
                new TestSagaState { Step = 99 },
                0), CancellationToken.None);

            await staleSave.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            loaded!.State.Step.Should().Be(1);
            loaded.Version.Should().Be(1);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that completion persists its flag and advances the optimistic concurrency version.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task CompleteAsync_ShouldPersistCompletedState()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-completed");
            await SaveNewAsync(store, correlation, 1).ConfigureAwait(false);

            await store.CompleteAsync(SagaCompleteItem.From(correlation, 1), CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            var completed = await store.QueryAsync(new SagaQueryFilter
            {
                IsCompleted = true,
                Take = 10
            }, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.State.Step.Should().Be(1);
            loaded.Version.Should().Be(2);
            loaded.IsCompleted.Should().BeTrue();
            completed.Should().ContainSingle();
            completed[0].Version.Should().Be(2);
            completed[0].IsCompleted.Should().BeTrue();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a bounded purge removes no more than its Take limit on each call.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task PurgeAsync_WithTake_ShouldRespectBatchLimit()
    {
        var store = CreateStore();
        try
        {
            for (var index = 0; index < 12; index++)
            {
                await SaveNewAsync(store, CreateCorrelation($"order-{index:00}"), index).ConfigureAwait(false);
            }

            var firstRemoved = await store.PurgeAsync(
                new SagaPurgeFilter { Take = 10 },
                CancellationToken.None).ConfigureAwait(false);
            var remaining = await store.QueryAsync(new SagaQueryFilter { Take = 20 }, CancellationToken.None).ConfigureAwait(false);

            firstRemoved.Should().Be(10);
            remaining.Should().HaveCount(2);
            remaining.Select(summary => summary.Correlation.CorrelationId).Should().OnlyHaveUniqueItems();

            var secondRemoved = await store.PurgeAsync(
                new SagaPurgeFilter { Take = 10 },
                CancellationToken.None).ConfigureAwait(false);
            var afterSecondPurge = await store.QueryAsync(
                new SagaQueryFilter { Take = 20 },
                CancellationToken.None).ConfigureAwait(false);

            secondRemoved.Should().Be(2);
            afterSecondPurge.Should().BeEmpty();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a held status and its reason round-trip through save and load.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAsync_WhenStatusIsHeld_ShouldRoundTripStatusAndReason()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-held");

            await store.SaveAsync(
                new SagaSaveItem<TestSagaState>(correlation, new TestSagaState { Step = 1 }, 0)
                {
                    Status = SagaStatus.Held,
                    StatusReason = "awaiting-approval"
                },
                CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            var summaries = await store.QueryAsync(new SagaQueryFilter
            {
                CorrelationId = "order-held",
                Take = 10
            }, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.Status.Should().Be(SagaStatus.Held);
            loaded.StatusReason.Should().Be("awaiting-approval");
            loaded.IsCompleted.Should().BeFalse();
            summaries.Should().ContainSingle();
            summaries[0].Status.Should().Be(SagaStatus.Held);
            summaries[0].StatusReason.Should().Be("awaiting-approval");
            summaries[0].IsCompleted.Should().BeFalse();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that completion of a held saga records the completed lifecycle state and clears the hold reason.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task CompleteAsync_WhenSagaIsHeld_ShouldRecordCompletedStatus()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-held-complete");

            await store.SaveAsync(
                new SagaSaveItem<TestSagaState>(correlation, new TestSagaState { Step = 1 }, 0)
                {
                    Status = SagaStatus.Held,
                    StatusReason = "awaiting-approval"
                },
                CancellationToken.None).ConfigureAwait(false);

            await store.CompleteAsync(SagaCompleteItem.From(correlation, 1), CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.Status.Should().Be(SagaStatus.Completed);
            loaded.StatusReason.Should().BeNull();
            loaded.IsCompleted.Should().BeTrue();
            loaded.Version.Should().Be(2);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that the lifecycle state filter returns only rows in the requested state.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task QueryAsync_WhenStatusFilterIsSet_ShouldReturnOnlyMatchingRows()
    {
        var store = CreateStore();
        try
        {
            var running = CreateCorrelation("order-status-running");
            var held = CreateCorrelation("order-status-held");
            var completed = CreateCorrelation("order-status-completed");

            await SaveNewAsync(store, running, 1).ConfigureAwait(false);
            await store.SaveAsync(
                new SagaSaveItem<TestSagaState>(held, new TestSagaState { Step = 2 }, 0)
                {
                    Status = SagaStatus.Held,
                    StatusReason = "awaiting-approval"
                },
                CancellationToken.None).ConfigureAwait(false);
            await store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(completed, new TestSagaState { Step = 3 }, 0),
                CancellationToken.None).ConfigureAwait(false);

            var heldRows = await store.QueryAsync(new SagaQueryFilter
            {
                SagaDefinitionId = "orders",
                Status = SagaStatus.Held,
                Take = 10
            }, CancellationToken.None).ConfigureAwait(false);
            var completedRows = await store.QueryAsync(new SagaQueryFilter
            {
                SagaDefinitionId = "orders",
                Status = SagaStatus.Completed,
                Take = 10
            }, CancellationToken.None).ConfigureAwait(false);
            var runningRows = await store.QueryAsync(new SagaQueryFilter
            {
                SagaDefinitionId = "orders",
                Status = SagaStatus.Running,
                Take = 10
            }, CancellationToken.None).ConfigureAwait(false);

            heldRows.Select(summary => summary.Correlation).Should().BeEquivalentTo([held]);
            heldRows[0].StatusReason.Should().Be("awaiting-approval");
            completedRows.Select(summary => summary.Correlation).Should().BeEquivalentTo([completed]);
            runningRows.Select(summary => summary.Correlation).Should().BeEquivalentTo([running]);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that save-and-complete inserts a completed row for a new saga and clears the supplied reason.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAndCompleteAsync_WhenSagaIsNew_ShouldInsertCompletedRow()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-save-complete-new");

            await store.SaveAndCompleteAsync(
                new SagaSaveItem<TestSagaState>(correlation, new TestSagaState { Step = 7 }, 0)
                {
                    StatusReason = "finished"
                },
                CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.State.Step.Should().Be(7);
            loaded.Version.Should().Be(1);
            loaded.IsCompleted.Should().BeTrue();
            loaded.Status.Should().Be(SagaStatus.Completed);
            loaded.StatusReason.Should().BeNull();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that save-and-complete on a held saga writes the final state, completes, and clears the hold reason.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAndCompleteAsync_WhenSagaWasHeld_ShouldClearStatusReason()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-save-complete-held");

            await store.SaveAsync(
                new SagaSaveItem<TestSagaState>(correlation, new TestSagaState { Step = 1 }, 0)
                {
                    Status = SagaStatus.Held,
                    StatusReason = "awaiting-approval"
                },
                CancellationToken.None).ConfigureAwait(false);

            await store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 2 }, 1),
                CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.State.Step.Should().Be(2);
            loaded.Version.Should().Be(2);
            loaded.IsCompleted.Should().BeTrue();
            loaded.Status.Should().Be(SagaStatus.Completed);
            loaded.StatusReason.Should().BeNull();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a saga completed through save-and-complete reports completion from its lifecycle state and
    ///     rejects later saves, including a save that carries the otherwise current version.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAndCompleteAsync_WhenRowIsCompleted_ShouldReadBackCompletedAndRejectLaterSaves()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-save-complete-guarded");

            await store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 7 }, 0),
                CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.Status.Should().Be(SagaStatus.Completed);
            loaded.IsCompleted.Should().BeTrue();
            loaded.Version.Should().Be(1);

            var staleSave = () => store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 8 }, 0),
                CancellationToken.None);

            await staleSave.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            var completedRowSave = () => store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 8 }, 1),
                CancellationToken.None);

            await completedRowSave.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            var reread = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            reread!.State.Step.Should().Be(7);
            reread.Version.Should().Be(1);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that save-and-complete writes the final state and completes an existing saga in one write.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAndCompleteAsync_WhenSagaExists_ShouldWriteFinalStateAndComplete()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-save-complete-existing");
            await SaveNewAsync(store, correlation, 1).ConfigureAwait(false);

            await store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 2 }, 1),
                CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);

            loaded.Should().NotBeNull();
            loaded!.State.Step.Should().Be(2);
            loaded.Version.Should().Be(2);
            loaded.IsCompleted.Should().BeTrue();
            loaded.Status.Should().Be(SagaStatus.Completed);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a stale save-and-complete is rejected and leaves the committed state unchanged.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task SaveAndCompleteAsync_WhenExpectedVersionIsStale_ShouldThrowConcurrencyException()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-save-complete-conflict");
            await SaveNewAsync(store, correlation, 1).ConfigureAwait(false);

            var staleWrite = () => store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 99 }, 2),
                CancellationToken.None);

            await staleWrite.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            var completedWrite = () => store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 99 }, 0),
                CancellationToken.None);

            await completedWrite.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            await store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 2 }, 1),
                CancellationToken.None).ConfigureAwait(false);

            var repeatedWrite = () => store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 3 }, 2),
                CancellationToken.None);

            await repeatedWrite.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            loaded!.State.Step.Should().Be(2);
            loaded.Version.Should().Be(2);
            loaded.IsCompleted.Should().BeTrue();
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a faulted saga is terminal: later saves and completions are rejected like a completed saga.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task FaultedSaga_WhenSavedOrCompletedAgain_ShouldThrowConcurrencyException()
    {
        var store = CreateStore();
        try
        {
            var correlation = CreateCorrelation("order-faulted-terminal");
            await store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0) with
                {
                    Status = SagaStatus.Faulted,
                    StatusReason = "payment-fault"
                },
                CancellationToken.None).ConfigureAwait(false);

            var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            loaded.Should().NotBeNull();
            loaded!.Status.Should().Be(SagaStatus.Faulted);
            loaded.IsCompleted.Should().BeFalse();

            var saveAgain = () => store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 2 }, 1),
                CancellationToken.None);

            await saveAgain.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            var completeAgain = () => store.CompleteAsync(
                SagaCompleteItem.From(correlation, 1),
                CancellationToken.None);

            await completeAgain.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

            var saveAndCompleteAgain = () => store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 2 }, 1),
                CancellationToken.None);

            await saveAndCompleteAgain.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);
        }
        finally
        {
            await ContractDisposal.DisposeAsync(store).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Builds a correlation in the test saga definition.
    /// </summary>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <param name="tenantId">The tenant identifier, or <see langword="null" /> for an unscoped saga.</param>
    /// <returns>The saga correlation.</returns>
    private static SagaCorrelation CreateCorrelation(string correlationId, string? tenantId = null)
    {
        return new SagaCorrelation
        {
            CorrelationId = correlationId,
            SagaDefinitionId = "orders",
            TenantId = tenantId
        };
    }

    /// <summary>
    ///     Saves a new saga row at version zero.
    /// </summary>
    /// <param name="store">The store under test.</param>
    /// <param name="correlation">The correlation that identifies the new saga.</param>
    /// <param name="step">The state step to persist.</param>
    /// <returns>A task that completes when the new row is saved.</returns>
    private static Task SaveNewAsync(ISagaStore store, SagaCorrelation correlation, int step)
    {
        return store.SaveAsync(SagaSaveItem<TestSagaState>.From(
            correlation,
            new TestSagaState { Step = step },
            0), CancellationToken.None);
    }

    /// <summary>
    ///     Holds the small state snapshot round-tripped by every saga store contract test.
    /// </summary>
    private sealed class TestSagaState
    {
        /// <summary>
        ///     Gets or sets the workflow step persisted by the store.
        /// </summary>
        public int Step { get; set; }
    }
}
