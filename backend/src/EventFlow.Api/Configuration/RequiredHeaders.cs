using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace EventFlow.Api.Configuration;

/// <summary>Endpoint metadata for a request header the endpoint requires, so the OpenAPI document declares it.</summary>
internal sealed record RequiredHeaderMetadata(string Name, string Description)
{
    public static readonly RequiredHeaderMetadata IdempotencyKey = new(IdempotencyFilter<object>.HeaderName,
        "A unique value per operation (for example a UUID). Retries with the same key and body replay the first response.");

    public static readonly RequiredHeaderMetadata IfMatch = new("If-Match",
        "The ETag from your last read of this record, for example \"1234\".");
}

/// <summary>Adds every <see cref="RequiredHeaderMetadata"/> of an endpoint to its OpenAPI operation.</summary>
internal sealed class RequiredHeadersOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        foreach (var header in context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<RequiredHeaderMetadata>())
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = header.Name,
                In = ParameterLocation.Header,
                Required = true,
                Description = header.Description,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }
    }
}
