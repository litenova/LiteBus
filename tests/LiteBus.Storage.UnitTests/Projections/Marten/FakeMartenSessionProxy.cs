using System.Data;
using System.Reflection;
using LiteBus.Projections.Storage.Marten;
using Marten;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

/// <summary>
///     Dispatch proxy that stands in for the application-owned Marten document store and the short sessions the
///     projection transaction runner opens from it.
/// </summary>
/// <remarks>
///     The same proxy class serves both roles: the store proxy created by <see cref="CreateStore" /> opens session
///     proxies, and each session proxy stages inserts, updates, and deletes in memory until
///     <c>SaveChangesAsync</c> applies them to the <see cref="FakeMartenProjectionDatabase" /> with optimistic
///     concurrency checks. Queries read committed state only, like a real lightweight session without an identity
///     map. Members the runner never calls throw <see cref="NotSupportedException" />.
/// </remarks>
public class FakeMartenSessionProxy : DispatchProxy
{
    private static readonly MethodInfo TaskFromResult = typeof(Task)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(method => method.Name == nameof(Task.FromResult) && method.IsGenericMethodDefinition);

    private SessionState? state;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FakeMartenSessionProxy" /> class.
    /// </summary>
    public FakeMartenSessionProxy()
    {
    }

    /// <summary>
    ///     Gets or sets the database the store and session proxies read and commit.
    /// </summary>
    /// <value>The in-memory stand-in for the Marten database.</value>
    public FakeMartenProjectionDatabase? Database { get; internal set; }

    /// <summary>
    ///     Creates a fake document store backed by one database.
    /// </summary>
    /// <param name="database">The database the store and its sessions read and commit.</param>
    /// <returns>A fake document store for the runner under test.</returns>
    public static IDocumentStore CreateStore(FakeMartenProjectionDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        var store = Create<IDocumentStore, FakeMartenSessionProxy>();
        ((FakeMartenSessionProxy) (object) store).Database = database;
        return store;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);

        args ??= [];
        var database = this.Database ?? throw new InvalidOperationException("Fake Marten proxy has no database.");

        if (targetMethod.DeclaringType == typeof(IDocumentStore))
        {
            return this.InvokeStore(targetMethod, args, database);
        }

        return this.InvokeSession(targetMethod, args, database);
    }

    private object? InvokeStore(MethodInfo targetMethod, object?[] args, FakeMartenProjectionDatabase database)
    {
        var parameters = targetMethod.GetParameters();

        if ((targetMethod.Name == nameof(IDocumentStore.LightweightSession) ||
            targetMethod.Name == nameof(IDocumentStore.QuerySession)) &&
            parameters.Length == 0)
        {
            return OpenSession(database);
        }

        if (targetMethod.Name == nameof(IDocumentStore.LightweightSession) &&
            parameters.Length == 1 &&
            parameters[0].ParameterType == typeof(IsolationLevel))
        {
            return OpenSession(database);
        }

        if (targetMethod.Name == nameof(IDocumentStore.QuerySession) &&
            parameters.Length == 1 &&
            parameters[0].ParameterType == typeof(string))
        {
            return OpenSession(database);
        }

        throw new NotSupportedException($"Fake Marten store does not support '{targetMethod.Name}'.");
    }

    private object? InvokeSession(MethodInfo targetMethod, object?[] args, FakeMartenProjectionDatabase database)
    {
        var state = this.state ?? throw new InvalidOperationException("Fake Marten store cannot act as a session.");
        var parameters = targetMethod.GetParameters();

        if (targetMethod is { Name: "LoadAsync", IsGenericMethod: true } &&
            parameters.Length == 2 &&
            parameters[0].ParameterType == typeof(string))
        {
            var id = (string) args[0]!;
            var documentType = targetMethod.GetGenericArguments()[0];
            return CoerceTask(targetMethod.ReturnType, LoadDocument(database, state, documentType, id));
        }

        if (targetMethod is { Name: "Insert", IsGenericMethod: true } &&
            parameters.Length == 1 &&
            parameters[0].ParameterType.IsArray)
        {
            state.Insert((System.Collections.IEnumerable) args[0]!);
            return null;
        }

        if (targetMethod is { Name: "Update", IsGenericMethod: true } &&
            parameters.Length == 1 &&
            parameters[0].ParameterType.IsArray)
        {
            state.Update((System.Collections.IEnumerable) args[0]!);
            return null;
        }

        if (targetMethod is { Name: "Delete", IsGenericMethod: true } &&
            parameters.Length == 1 &&
            parameters[0].ParameterType == typeof(string))
        {
            state.Delete((string) args[0]!);
            return null;
        }

        if (targetMethod is { Name: "Query", IsGenericMethod: true } && parameters.Length == 0)
        {
            return QueryDocuments(database, targetMethod.GetGenericArguments()[0]);
        }

        if (targetMethod.Name == "SaveChangesAsync" &&
            (parameters.Length == 0 ||
                (parameters.Length == 1 && parameters[0].ParameterType == typeof(CancellationToken))))
        {
            SaveChanges(database, state);
            return CoerceTask(targetMethod.ReturnType, null);
        }

        if (targetMethod.Name == "Dispose")
        {
            return null;
        }

        if (targetMethod.Name == "DisposeAsync")
        {
            return CoerceTask(targetMethod.ReturnType, null);
        }

        throw new NotSupportedException($"Fake Marten session does not support '{targetMethod.Name}'.");
    }

    private static IDocumentSession OpenSession(FakeMartenProjectionDatabase database)
    {
        var session = Create<IDocumentSession, FakeMartenSessionProxy>();
        var proxy = (FakeMartenSessionProxy) (object) session;
        proxy.Database = database;
        proxy.state = new SessionState();
        return session;
    }

    private static object? LoadDocument(FakeMartenProjectionDatabase database, SessionState state, Type documentType, string id)
    {
        if (documentType == typeof(MartenProcessedProjectionEvent))
        {
            var marker = database.FindMarker(id);

            if (marker is not null)
            {
                state.RecordLoaded(id, 0);
            }

            return marker;
        }

        if (documentType == typeof(MartenProjectionDocument))
        {
            var stored = database.FindRow(id);

            if (stored is not null)
            {
                state.RecordLoaded(id, stored.Version);
            }

            return stored?.Document;
        }

        throw new NotSupportedException($"Fake Marten session does not load '{documentType.FullName}'.");
    }

    private static object QueryDocuments(FakeMartenProjectionDatabase database, Type documentType)
    {
        var queryableType = typeof(FakeMartenQueryable<>).MakeGenericType(documentType);

        if (documentType == typeof(MartenProcessedProjectionEvent))
        {
            var snapshot = database.Markers.AsQueryable();
            return Activator.CreateInstance(queryableType, snapshot)!;
        }

        if (documentType == typeof(MartenProjectionDocument))
        {
            var snapshot = database.Rows.AsQueryable();
            return Activator.CreateInstance(queryableType, snapshot)!;
        }

        throw new NotSupportedException($"Fake Marten session does not query '{documentType.FullName}'.");
    }

    private static void SaveChanges(FakeMartenProjectionDatabase database, SessionState state)
    {
        database.OnSaving?.Invoke(database);
        database.ThrowQueuedSaveFailure();

        foreach (var id in state.Deletes)
        {
            database.DeleteDocument(id);
            state.Inserts.Remove(id);
            state.Updates.Remove(id);
        }

        foreach (var entry in state.Updates)
        {
            if (!state.LoadedVersions.TryGetValue(entry.Key, out var loadedVersion))
            {
                throw new InvalidOperationException($"Fake Marten session received an update for row '{entry.Key}' it never loaded.");
            }

            if (entry.Value is MartenProjectionDocument row)
            {
                database.UpdateRow(row, loadedVersion);
            }
            else
            {
                throw new NotSupportedException($"Fake Marten session does not update '{entry.Value?.GetType().FullName ?? "null"}'.");
            }
        }

        foreach (var entry in state.Inserts)
        {
            if (entry.Value is MartenProcessedProjectionEvent marker)
            {
                database.InsertMarker(marker);
            }
            else if (entry.Value is MartenProjectionDocument row)
            {
                database.InsertRow(row);
            }
            else
            {
                throw new NotSupportedException($"Fake Marten session does not insert '{entry.Value?.GetType().FullName ?? "null"}'.");
            }
        }

        state.Inserts.Clear();
        state.Updates.Clear();
        state.Deletes.Clear();
    }

    private static object? CoerceTask(Type returnType, object? value)
    {
        if (returnType == typeof(Task))
        {
            return Task.CompletedTask;
        }

        if (returnType == typeof(ValueTask))
        {
            return default(ValueTask);
        }

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var documentType = returnType.GetGenericArguments()[0];
            return TaskFromResult.MakeGenericMethod(documentType).Invoke(null, [value]);
        }

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            var documentType = returnType.GetGenericArguments()[0];
            return Activator.CreateInstance(typeof(ValueTask<>).MakeGenericType(documentType), value);
        }

        return value;
    }

    private sealed class SessionState
    {
        public readonly Dictionary<string, int> LoadedVersions = new(StringComparer.Ordinal);

        public readonly Dictionary<string, object> Inserts = new(StringComparer.Ordinal);

        public readonly Dictionary<string, object> Updates = new(StringComparer.Ordinal);

        public readonly HashSet<string> Deletes = new(StringComparer.Ordinal);

        public void RecordLoaded(string id, int version)
        {
            this.LoadedVersions[id] = version;
        }

        public void Insert(System.Collections.IEnumerable documents)
        {
            foreach (var document in documents)
            {
                this.Inserts[DocumentId(document)] = document;
            }
        }

        public void Update(System.Collections.IEnumerable documents)
        {
            foreach (var document in documents)
            {
                this.Updates[DocumentId(document)] = document;
            }
        }

        public void Delete(string id)
        {
            this.Deletes.Add(id);
        }

        private static string DocumentId(object document)
        {
            if (document is MartenProcessedProjectionEvent marker)
            {
                return marker.Id;
            }

            if (document is MartenProjectionDocument row)
            {
                return row.Id;
            }

            throw new NotSupportedException($"Fake Marten session does not stage '{document.GetType().FullName}'.");
        }
    }
}
