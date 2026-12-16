using System.Collections;
using System.Reflection;
using LiteBus.Projections.Storage.Marten;
using Marten;

namespace LiteBus.Enterprise.UnitTests.Projections;

/// <summary>
///     Dispatch proxy that stands in for the Marten document store and the short sessions the projection
///     transaction runner opens from it.
/// </summary>
/// <remarks>
///     The store role opens session proxies; each session proxy stages inserts, updates, and deletes in memory
///     until <c>SaveChangesAsync</c> applies them to the <see cref="FakeProjectionsMartenDatabase" />. Members
///     the runner never calls throw <see cref="NotSupportedException" />.
/// </remarks>
public class FakeProjectionsMartenSessionProxy : DispatchProxy
{
    /// <summary>
    ///     The <see cref="Task.FromResult{TResult}" /> method used to build typed completed tasks.
    /// </summary>
    private static readonly MethodInfo TaskFromResult = typeof(Task)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(method => method.Name == nameof(Task.FromResult) && method.IsGenericMethodDefinition);

    /// <summary>
    ///     The staged writes of the session role, or <see langword="null" /> for the store role.
    /// </summary>
    private SessionState? state;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FakeProjectionsMartenSessionProxy" /> class.
    /// </summary>
    public FakeProjectionsMartenSessionProxy()
    {
    }

    /// <summary>
    ///     Gets or sets the database the store and session proxies read and commit.
    /// </summary>
    /// <value>The in-memory stand-in for the Marten database.</value>
    public FakeProjectionsMartenDatabase? Database { get; internal set; }

    /// <summary>
    ///     Creates a fake document store backed by one database.
    /// </summary>
    /// <param name="database">The database the store and its sessions read and commit.</param>
    /// <returns>A fake document store for the runner under test.</returns>
    public static IDocumentStore CreateStore(FakeProjectionsMartenDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        var store = Create<IDocumentStore, FakeProjectionsMartenSessionProxy>();
        ((FakeProjectionsMartenSessionProxy) (object) store).Database = database;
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
            return InvokeStore(targetMethod, database);
        }

        return InvokeSession(targetMethod, args, database);
    }

    /// <summary>
    ///     Handles one store call by opening a session proxy.
    /// </summary>
    /// <param name="targetMethod">The store method called.</param>
    /// <param name="database">The database the new session commits to.</param>
    /// <returns>The session proxy.</returns>
    private static object InvokeStore(MethodInfo targetMethod, FakeProjectionsMartenDatabase database)
    {
        if (targetMethod.Name is nameof(IDocumentStore.LightweightSession) or nameof(IDocumentStore.QuerySession))
        {
            return OpenSession(database);
        }

        throw new NotSupportedException($"Fake Marten store does not support '{targetMethod.Name}'.");
    }

    /// <summary>
    ///     Handles one session call against the staged state.
    /// </summary>
    /// <param name="targetMethod">The session method called.</param>
    /// <param name="args">The call arguments.</param>
    /// <param name="database">The database the session reads and commits to.</param>
    /// <returns>The call result, or <see langword="null" /> for void calls.</returns>
    private object? InvokeSession(MethodInfo targetMethod, object?[] args, FakeProjectionsMartenDatabase database)
    {
        var state = this.state ?? throw new InvalidOperationException("Fake Marten store cannot act as a session.");
        var parameters = targetMethod.GetParameters();

        if (targetMethod is { Name: "LoadAsync", IsGenericMethod: true } &&
            parameters.Length >= 1 &&
            parameters[0].ParameterType == typeof(string))
        {
            var id = (string) args[0]!;
            var documentType = targetMethod.GetGenericArguments()[0];
            return CoerceTask(targetMethod.ReturnType, LoadDocument(database, documentType, id));
        }

        if (targetMethod is { Name: "Insert", IsGenericMethod: true } && parameters.Length == 1)
        {
            StageDocuments(state.Inserts, args[0]);
            return null;
        }

        if (targetMethod is { Name: "Update", IsGenericMethod: true } && parameters.Length == 1)
        {
            StageDocuments(state.Updates, args[0]);
            return null;
        }

        if (targetMethod is { Name: "Delete", IsGenericMethod: true } &&
            parameters.Length == 1 &&
            parameters[0].ParameterType == typeof(string))
        {
            state.Deletes.Add((string) args[0]!);
            return null;
        }

        if (targetMethod.Name == "SaveChangesAsync")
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

    /// <summary>
    ///     Opens one session proxy over a database.
    /// </summary>
    /// <param name="database">The database the session commits to.</param>
    /// <returns>The session proxy.</returns>
    private static IDocumentSession OpenSession(FakeProjectionsMartenDatabase database)
    {
        var session = Create<IDocumentSession, FakeProjectionsMartenSessionProxy>();
        var proxy = (FakeProjectionsMartenSessionProxy) (object) session;
        proxy.Database = database;
        proxy.state = new SessionState();
        return session;
    }

    /// <summary>
    ///     Loads one document by identity and type.
    /// </summary>
    /// <param name="database">The database to read.</param>
    /// <param name="documentType">The document type requested.</param>
    /// <param name="id">The document identity.</param>
    /// <returns>The committed document copy, or <see langword="null" /> when absent.</returns>
    private static object? LoadDocument(FakeProjectionsMartenDatabase database, Type documentType, string id)
    {
        if (documentType == typeof(MartenProcessedProjectionEvent))
        {
            return database.FindMarker(id);
        }

        if (documentType == typeof(MartenProjectionDocument))
        {
            return database.FindRow(id);
        }

        throw new NotSupportedException($"Fake Marten session does not load '{documentType.FullName}'.");
    }

    /// <summary>
    ///     Stages one document, or every document of one enumerable argument, by identity.
    /// </summary>
    /// <param name="staged">The staged documents by identity.</param>
    /// <param name="argument">The insert or update argument.</param>
    private static void StageDocuments(Dictionary<string, object> staged, object? argument)
    {
        if (argument is IEnumerable documents and not string)
        {
            foreach (var document in documents)
            {
                staged[DocumentId(document)] = document;
            }

            return;
        }

        staged[DocumentId(argument!)] = argument!;
    }

    /// <summary>
    ///     Applies the staged deletes, updates, and inserts to the database.
    /// </summary>
    /// <param name="database">The database to commit to.</param>
    /// <param name="state">The staged session state.</param>
    private static void SaveChanges(FakeProjectionsMartenDatabase database, SessionState state)
    {
        foreach (var id in state.Deletes)
        {
            database.DeleteDocument(id);
            state.Inserts.Remove(id);
            state.Updates.Remove(id);
        }

        foreach (var entry in state.Updates)
        {
            if (entry.Value is MartenProjectionDocument row)
            {
                database.UpdateRow(row);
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

    /// <summary>
    ///     Builds the task a session method returns.
    /// </summary>
    /// <param name="returnType">The declared return type.</param>
    /// <param name="value">The result value for a typed task.</param>
    /// <returns>The completed task.</returns>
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

    /// <summary>
    ///     Reads the identity of one staged document.
    /// </summary>
    /// <param name="document">The staged document.</param>
    /// <returns>The document identity.</returns>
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

    /// <summary>
    ///     The writes one session stages until it commits.
    /// </summary>
    private sealed class SessionState
    {
        /// <summary>
        ///     Gets the staged inserts by document identity.
        /// </summary>
        public Dictionary<string, object> Inserts { get; } = new(StringComparer.Ordinal);

        /// <summary>
        ///     Gets the staged updates by document identity.
        /// </summary>
        public Dictionary<string, object> Updates { get; } = new(StringComparer.Ordinal);

        /// <summary>
        ///     Gets the identities staged for deletion.
        /// </summary>
        public HashSet<string> Deletes { get; } = new(StringComparer.Ordinal);
    }
}
