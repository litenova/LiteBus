using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace LiteBus.Extensions.AspNetCore.OpenApi;

/// <summary>
///     Adds the problem members LiteBus sends to the problem schemas of an OpenAPI document.
/// </summary>
/// <remarks>
///     <para>
///         The generated <c>ProblemDetails</c> schema carries only <c>type</c>, <c>title</c>, <c>status</c>,
///         <c>detail</c> and <c>instance</c>, while LiteBus answers refusals with a <c>traceId</c> and, when a
///         refusal carries a code and <see cref="RefusalProblemOptions.IncludeRefusalCode" /> is
///         <see langword="true" />, with a <c>code</c> member. For validation refusals written by the default
///         validation errors writer, it also writes an <c>errors</c> member beside an <c>errorCodes</c> member.
///         The transformer adds those members to every component schema named in
///         <see cref="LiteBusProblemSchemaOptions.ProblemSchemaNames" />, so generated clients type the members
///         the service actually sends. The fixed <c>errors</c> and <c>errorCodes</c> dictionary schemas assume
///         the default writer; a host that configures another validation errors writer sends a different shape
///         for those members.
///     </para>
///     <para>
///         When <see cref="LiteBusProblemSchemaOptions.IncludeRefusalCodes" /> is set, an
///         <c>x-litebus-refusal-codes</c> extension is attached to each problem response whose status code has
///         catalog mappings, listing the refusal codes the catalog answers at that status code, ordered by code.
///         Only catalogs derived from <see cref="RefusalProblemCatalog" /> expose their mappings; any other
///         <see cref="IRefusalProblemCatalog" /> implementation leaves responses unannotated.
///     </para>
///     <para>
///         Properties and extensions the document already defines are left untouched: enriching a document twice
///         changes nothing the second time.
///     </para>
/// </remarks>
public sealed class LiteBusProblemSchemaTransformer : IOpenApiDocumentTransformer
{
    private const string RefusalCodesExtensionName = "x-litebus-refusal-codes";

    private const string CodePropertyName = "code";

    private const string TraceIdPropertyName = "traceId";

    private const string ErrorsPropertyName = "errors";

    private const string ErrorCodesPropertyName = "errorCodes";

    private const string ProblemMediaTypePrefix = "application/problem+";

    private const string CodeDescription =
        "The machine-readable refusal code the decision supplied, when it supplied one.";

    private const string TraceIdDescription = "The trace identifier of the request that produced the problem.";

    private const string ErrorsDescription =
        "The validation failures keyed by member, with message-level failures under an empty key, in the same shape as ValidationProblemDetails.Errors.";

    private const string ErrorCodesDescription =
        "The per-failure validation codes keyed by member and aligned by index to the errors messages, with null where a failure supplied no code.";

    private readonly LiteBusProblemSchemaOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LiteBusProblemSchemaTransformer" /> class.
    /// </summary>
    /// <param name="options">The configured problem schema names and refusal code policy.</param>
    public LiteBusProblemSchemaTransformer(IOptions<LiteBusProblemSchemaOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Value);

        _options = options.Value;
    }

    /// <inheritdoc />
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);

        var catalog = _options.IncludeRefusalCodes ? ResolveCatalog(context) : null;

        TransformDocument(document, catalog);

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Adds the LiteBus problem members, and optionally the per-status refusal codes, to a document.
    /// </summary>
    /// <param name="document">The OpenAPI document to enrich.</param>
    /// <param name="catalog">The catalog refusal codes are read from, or <see langword="null" /> to skip refusal codes.</param>
    /// <remarks>
    ///     <para>
    ///         Applies the same enrichment <see cref="TransformAsync" /> applies, without needing the document
    ///         transformer context, so design-time tooling and tests can enrich a document they built themselves.
    ///         Refusal codes are added only when <see cref="LiteBusProblemSchemaOptions.IncludeRefusalCodes" /> is
    ///         set and <paramref name="catalog" /> carries mappings.
    ///     </para>
    /// </remarks>
    public void TransformDocument(OpenApiDocument document, IRefusalProblemCatalog? catalog)
    {
        ArgumentNullException.ThrowIfNull(document);

        AddProblemMembers(document);

        if (_options.IncludeRefusalCodes && catalog is not null)
        {
            AddRefusalCodes(document, catalog);
        }
    }

    private IRefusalProblemCatalog ResolveCatalog(OpenApiDocumentTransformerContext context)
    {
        if (_options.RefusalCatalog is not null)
        {
            return _options.RefusalCatalog;
        }

        var services = context.ApplicationServices;

        if (services is not null && services.GetService<IRefusalProblemCatalog>() is IRefusalProblemCatalog registered)
        {
            return registered;
        }

        return RefusalProblemCatalog.Default;
    }

    private void AddProblemMembers(OpenApiDocument document)
    {
        var schemas = document.Components?.Schemas;

        if (schemas is null)
        {
            return;
        }

        foreach (var name in _options.ProblemSchemaNames)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (!schemas.TryGetValue(name, out var candidate) || candidate is not OpenApiSchema schema)
            {
                continue;
            }

            schema.Properties ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);

            if (!schema.Properties.ContainsKey(CodePropertyName))
            {
                schema.Properties[CodePropertyName] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Description = CodeDescription,
                };
            }

            if (!schema.Properties.ContainsKey(TraceIdPropertyName))
            {
                schema.Properties[TraceIdPropertyName] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Description = TraceIdDescription,
                };
            }

            if (!schema.Properties.ContainsKey(ErrorsPropertyName))
            {
                schema.Properties[ErrorsPropertyName] = CreateErrorsSchema();
            }

            if (!schema.Properties.ContainsKey(ErrorCodesPropertyName))
            {
                schema.Properties[ErrorCodesPropertyName] = CreateErrorCodesSchema();
            }
        }
    }

    private static OpenApiSchema CreateErrorsSchema()
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Description = ErrorsDescription,
            AdditionalPropertiesAllowed = true,
            AdditionalProperties = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = new OpenApiSchema { Type = JsonSchemaType.String },
            },
        };
    }

    private static OpenApiSchema CreateErrorCodesSchema()
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Description = ErrorCodesDescription,
            AdditionalPropertiesAllowed = true,
            AdditionalProperties = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
            },
        };
    }

    private static void AddRefusalCodes(OpenApiDocument document, IRefusalProblemCatalog catalog)
    {
        if (catalog is not RefusalProblemCatalog exportable)
        {
            return;
        }

        var codesByStatus = GroupCodesByStatus(exportable);

        if (codesByStatus.Count == 0 || document.Paths is null)
        {
            return;
        }

        foreach (var path in document.Paths.Values)
        {
            if (path?.Operations is null)
            {
                continue;
            }

            foreach (var operation in path.Operations.Values)
            {
                if (operation?.Responses is null)
                {
                    continue;
                }

                foreach (var (statusKey, response) in operation.Responses)
                {
                    AnnotateResponse(statusKey, response, codesByStatus);
                }
            }
        }
    }

    private static Dictionary<int, List<string>> GroupCodesByStatus(RefusalProblemCatalog catalog)
    {
        var codesByStatus = new Dictionary<int, List<string>>();

        foreach (var mapping in catalog.Export().Mappings)
        {
            if (!codesByStatus.TryGetValue(mapping.StatusCode, out var codes))
            {
                codes = [];
                codesByStatus[mapping.StatusCode] = codes;
            }

            if (!codes.Contains(mapping.Pattern))
            {
                codes.Add(mapping.Pattern);
            }
        }

        foreach (var codes in codesByStatus.Values)
        {
            codes.Sort(StringComparer.Ordinal);
        }

        return codesByStatus;
    }

    private static void AnnotateResponse(
        string statusKey,
        IOpenApiResponse response,
        Dictionary<int, List<string>> codesByStatus)
    {
        if (response is not OpenApiResponse problem
            || !int.TryParse(statusKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out var statusCode)
            || !codesByStatus.TryGetValue(statusCode, out var codes)
            || !IsProblemResponse(problem))
        {
            return;
        }

        problem.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);

        if (problem.Extensions.ContainsKey(RefusalCodesExtensionName))
        {
            return;
        }

        var nodes = new List<JsonNode>(codes.Count);

        foreach (var code in codes)
        {
            nodes.Add(JsonValue.Create(code)!);
        }

        JsonNode[] items = [.. nodes];

        problem.Extensions[RefusalCodesExtensionName] = new JsonNodeExtension(new JsonArray(items));
    }

    private static bool IsProblemResponse(OpenApiResponse response)
    {
        if (response.Content is null)
        {
            return false;
        }

        foreach (var contentType in response.Content.Keys)
        {
            if (contentType is not null
                && contentType.StartsWith(ProblemMediaTypePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
