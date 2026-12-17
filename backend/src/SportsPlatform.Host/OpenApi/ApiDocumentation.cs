using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Entitlements;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.Host.OpenApi;

/// <summary>
/// The OpenAPI document (docs/architecture/api-conventions.md, "OpenAPI and clients"). It is generated in every
/// environment so the CLI can export it (<c>contracts/openapi.json</c>, the source of the TypeScript client); the
/// document and Scalar are served over HTTP in Development only.
/// </summary>
public static class ApiDocumentation
{
    public const string DocumentName = "v1";

    public const string DocumentPath = "/openapi/{documentName}.json";

    public const string ScalarPath = "/scalar";

    public const string ProblemDetailsSchema = "ProblemDetails";

    public static IServiceCollection AddApiDocumentation(this IServiceCollection services)
    {
        services.AddOpenApi(DocumentName, options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer(DescribeDocumentAsync);
            options.AddSchemaTransformer(DescribeProblemDetails);
            options.AddSchemaTransformer(DescribeEntitlementValues);
            options.AddSchemaTransformer(DescribeParameterValues);
            options.AddOperationTransformer(ListErrorCodes);
            options.AddOperationTransformer(DescribeStrictJsonBodyAsync);
            options.AddOperationTransformer(DescribeRowVersionHeaders);
            options.AddOperationTransformer(DescribeQueryValues);
            options.AddOperationTransformer(DescribeQueryIntegers);
            options.AddOperationTransformer(DescribeQueryUuids);
            options.AddOperationTransformer(DescribeQueryTexts);
        });
        return services;
    }

    public static IEndpointRouteBuilder MapApiDocumentation(this IEndpointRouteBuilder endpoints, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment.IsDevelopment())
        {
            endpoints.MapOpenApi(DocumentPath).AllowPublic();
            endpoints.MapScalarApiReference(ScalarPath).AllowPublic();
        }

        return endpoints;
    }

    /// <summary>The document as the CLI writes it: OpenAPI 3.1 JSON, LF line endings, trailing newline.</summary>
    public static async Task<string> ExportAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var provider = services.GetRequiredKeyedService<IOpenApiDocumentProvider>(DocumentName);
        var document = await provider.GetOpenApiDocumentAsync(cancellationToken);
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1, cancellationToken);
        return json.ReplaceLineEndings("\n").TrimEnd('\n') + "\n";
    }

    private static async Task DescribeDocumentAsync(
        OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "MSP API",
            Version = DocumentName,
            Description = "Multi-sport competition platform. Errors are Problem Details with a stable `code` " +
                "(contracts/errors.json) and the request's `correlationId`.",
        };

        // Servers come from the request that asked for the document; the committed file must not depend on it.
        document.Servers = null;

        // Clients need the error shape even before an endpoint declares an error response.
        if (document.Components?.Schemas?.ContainsKey(ProblemDetailsSchema) != true)
        {
            var schema = await context.GetOrCreateSchemaAsync(typeof(ProblemDetails), cancellationToken: cancellationToken);
            document.AddComponent(ProblemDetailsSchema, schema);
        }
    }

    // `code` and `correlationId` are on every error response (ApiConventions); the framework types (ProblemDetails and
    // its validation subtypes) don't know them.
    private static Task DescribeProblemDetails(
        OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (!typeof(ProblemDetails).IsAssignableFrom(context.JsonTypeInfo.Type))
        {
            return Task.CompletedTask;
        }

        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
        schema.Properties[ProblemFields.Code] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Stable error code, `<AREA>_<CONDITION>` (contracts/errors.json). Clients branch on it.",
        };
        schema.Properties[ProblemFields.CorrelationId] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "The request's correlation ID (also the `X-Correlation-Id` response header).",
        };
        // HttpValidationProblemDetails has its own `errors` (a dictionary); ours is the field list of RequestValidationExtensions.
        if (!schema.Properties.ContainsKey(ProblemFields.Errors))
        {
            schema.Properties[ProblemFields.Errors] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Description = "Validation failures, one per field: `field` (camelCase) and `code`.",
                Items = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["field"] = new OpenApiSchema { Type = JsonSchemaType.String },
                        ["code"] = new OpenApiSchema { Type = JsonSchemaType.String },
                    },
                    Required = new HashSet<string> { "field", "code" },
                },
            };
        }

        schema.Required ??= new HashSet<string>();
        schema.Required.Add(ProblemFields.Code);
        schema.Required.Add(ProblemFields.CorrelationId);
        return Task.CompletedTask;
    }

    // EntitlementValue has its own JSON converter, so the generator can't see its shape: one of three one-property objects.
    private static Task DescribeEntitlementValues(
        OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.JsonTypeInfo.Type != typeof(EntitlementValue))
        {
            return Task.CompletedTask;
        }

        static OpenApiSchema OneProperty(string name, JsonSchemaType type, string description) => new()
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema> { [name] = new OpenApiSchema { Type = type, Description = description } },
            Required = new HashSet<string> { name },
            AdditionalPropertiesAllowed = false,
        };

        schema.Type = JsonSchemaType.Object;
        schema.Properties = null;
        schema.Required = null;
        schema.Description = "An entitlement's value, by its type: `{ enabled }` (BOOLEAN), `{ limit }` (QUOTA; null = " +
            "unlimited) or `{ level }` (LEVEL; null = none).";
        schema.OneOf =
        [
            OneProperty(EntitlementValueJsonConverter.Enabled, JsonSchemaType.Boolean, "BOOLEAN: on or off."),
            OneProperty(EntitlementValueJsonConverter.Limit, JsonSchemaType.Integer | JsonSchemaType.Null, "QUOTA: the most items; null = unlimited."),
            OneProperty(EntitlementValueJsonConverter.Level, JsonSchemaType.String | JsonSchemaType.Null, "LEVEL: a level code; null = none."),
        ];
        return Task.CompletedTask;
    }

    // ParameterValue has its own JSON converter: the bare value of a format's or a template's parameter. A map of them
    // (a snapshot's format parameters, the preview's body) gets the same value schema, which the generator can't infer.
    private static Task DescribeParameterValues(
        OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type == typeof(ParameterValue))
        {
            schema.Type = null;
            schema.Properties = null;
            schema.Required = null;
            schema.Description = _parameterValueDescription;
            schema.OneOf = ParameterValueSchemas();
        }
        else if (type.IsGenericType
            && type.GetGenericArguments() is [var key, var value]
            && key == typeof(string)
            && value == typeof(ParameterValue)
            && typeof(IEnumerable<KeyValuePair<string, ParameterValue>>).IsAssignableFrom(type))
        {
            schema.AdditionalProperties = new OpenApiSchema { Description = _parameterValueDescription, OneOf = ParameterValueSchemas() };
        }

        return Task.CompletedTask;
    }

    private const string _parameterValueDescription =
        "A parameter's value, by the parameter's type: a whole number (NUMBER), true or false (FLAG), one of its values " +
        "(CHOICE), an ordered list of its values, each once (LIST), or a day as an ISO date (DATE); null for a nullable " +
        "parameter left empty.";

    private static List<IOpenApiSchema> ParameterValueSchemas() =>
    [
        new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
        new OpenApiSchema { Type = JsonSchemaType.Boolean },
        new OpenApiSchema { Type = JsonSchemaType.String },
        new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String } },
        new OpenApiSchema { Type = JsonSchemaType.Null },
    ];

    // ProducesErrors adds one Problem Details response per status; name the codes each status can carry.
    private static Task ListErrorCodes(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        // Every declaration counts: ProducesErrors may be called on a route group and again on the endpoint.
        var declared = context.Description.ActionDescriptor.EndpointMetadata.OfType<DeclaredErrorsMetadata>()
            .SelectMany(metadata => metadata.Errors)
            .ToList();
        if (declared.Count == 0 || operation.Responses is null)
        {
            return Task.CompletedTask;
        }

        foreach (var group in declared.GroupBy(error => error.Kind.ToStatusCode()))
        {
            var status = group.Key.ToString(CultureInfo.InvariantCulture);
            if (operation.Responses.TryGetValue(status, out var response) && response is OpenApiResponse openApiResponse)
            {
                var codes = group.Select(error => error.Code).Distinct().Order(StringComparer.Ordinal).ToList();
                openApiResponse.Description = "Problem Details; `code`: " + string.Join(", ", codes.Select(code => $"`{code}`"));
                openApiResponse.Extensions ??= new Dictionary<string, IOpenApiExtension>();
                openApiResponse.Extensions["x-error-codes"] = new JsonNodeExtension(new JsonArray([.. codes.Select(code => JsonValue.Create(code))]));
            }
        }

        return Task.CompletedTask;
    }

    // The endpoint binds a JsonElement and reads it with StrictJsonBody: show the request it accepts, as a component
    // like any other body, rather than any JSON.
    private static async Task DescribeStrictJsonBodyAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<StrictJsonBodyMetadata>().SingleOrDefault() is not { } strict
            || context.Document is not { } document)
        {
            return;
        }

        var name = strict.RequestType.Name;
        if (document.Components?.Schemas?.ContainsKey(name) != true)
        {
            var schema = await context.GetOrCreateSchemaAsync(strict.RequestType, cancellationToken: cancellationToken);
            document.AddComponent(name, schema);
        }

        operation.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["application/json"] = new() { Schema = new OpenApiSchemaReference(name, document) },
            },
        };
    }

    // RowVersionEndpointExtensions: the precondition a change takes and the tag a read or change returns.
    private static Task DescribeRowVersionHeaders(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<AcceptsIfMatchMetadata>().Any())
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = HeaderNames.IfMatch,
                In = ParameterLocation.Header,
                Required = false,
                Description = "The `ETag` of the last read (or `*`). If the resource changed since, the change fails with " +
                    "409 `*_CONCURRENCY_CONFLICT`; a body `version`, if also sent, must match too.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }

        if (metadata.OfType<ReturnsETagMetadata>().LastOrDefault() is { } returnsETag && operation.Responses is not null)
        {
            foreach (var (_, response) in operation.Responses.Where(r => r.Key.StartsWith('2')))
            {
                if (response is OpenApiResponse openApiResponse)
                {
                    openApiResponse.Headers ??= new Dictionary<string, IOpenApiHeader>();
                    openApiResponse.Headers[HeaderNames.ETag] = new OpenApiHeader
                    {
                        Description = returnsETag.Description
                            ?? "The resource's `version`, quoted (a strong entity tag). Send it back as `If-Match`.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    };
                }
            }
        }

        return Task.CompletedTask;
    }

    // QueryValues: a query parameter bound as text that accepts only these values.
    private static Task DescribeQueryValues(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var declared = metadata.OfType<QueryValuesMetadata>().Select(d => (ParameterLocation.Query, d.Name, d.Values))
            .Concat(metadata.OfType<PathValuesMetadata>().Select(d => (ParameterLocation.Path, d.Name, d.Values)));
        foreach (var (location, name, values) in declared)
        {
            var parameter = operation.Parameters?.OfType<OpenApiParameter>()
                .SingleOrDefault(p => p.In == location && p.Name == name)
                ?? throw new InvalidOperationException($"{context.Description.RelativePath} has no {location} parameter {name}.");
            parameter.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value))],
            };
        }

        return Task.CompletedTask;
    }

    // QueryValues: a query parameter bound as text that takes a whole number.
    private static Task DescribeQueryIntegers(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var declared in context.Description.ActionDescriptor.EndpointMetadata.OfType<QueryIntegerMetadata>())
        {
            var parameter = operation.Parameters?.OfType<OpenApiParameter>()
                .SingleOrDefault(p => p.In == ParameterLocation.Query && p.Name == declared.Name)
                ?? throw new InvalidOperationException($"{context.Description.RelativePath} has no query parameter {declared.Name}.");
            parameter.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Integer,
                Minimum = declared.Minimum.ToString(CultureInfo.InvariantCulture),
                Maximum = declared.Maximum?.ToString(CultureInfo.InvariantCulture),
                Default = declared.Default is { } value ? JsonValue.Create(value) : null,
            };
        }

        return Task.CompletedTask;
    }

    // QueryValues: a query parameter bound as text that takes a UUID.
    private static Task DescribeQueryUuids(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var declared in context.Description.ActionDescriptor.EndpointMetadata.OfType<QueryUuidMetadata>())
        {
            var parameter = operation.Parameters?.OfType<OpenApiParameter>()
                .SingleOrDefault(p => p.In == ParameterLocation.Query && p.Name == declared.Name)
                ?? throw new InvalidOperationException($"{context.Description.RelativePath} has no query parameter {declared.Name}.");
            parameter.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
        }

        return Task.CompletedTask;
    }

    // QueryValues: a query parameter bound as text that takes free text of a length, required or not.
    private static Task DescribeQueryTexts(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var declared in context.Description.ActionDescriptor.EndpointMetadata.OfType<QueryTextMetadata>())
        {
            var parameter = operation.Parameters?.OfType<OpenApiParameter>()
                .SingleOrDefault(p => p.In == ParameterLocation.Query && p.Name == declared.Name)
                ?? throw new InvalidOperationException($"{context.Description.RelativePath} has no query parameter {declared.Name}.");
            parameter.Required = declared.Required;
            parameter.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                MinLength = declared.MinLength,
                MaxLength = declared.MaxLength,
            };
        }

        return Task.CompletedTask;
    }
}
