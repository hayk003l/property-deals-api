using System.Text.Json;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace PropertyDeals.API.OpenApi;

/// <summary>
/// Query records such as <c>GetDealsQuery</c> are documented with their C# property names
/// (<c>Status</c>, <c>PageSize</c>). This renames query parameters to camelCase so the document
/// matches the JSON bodies. Binding is case-insensitive, so both spellings keep working.
/// </summary>
public sealed class CamelCaseQueryParametersTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
        {
            if (parameter.In == ParameterLocation.Query && !string.IsNullOrEmpty(parameter.Name))
            {
                parameter.Name = JsonNamingPolicy.CamelCase.ConvertName(parameter.Name);
            }
        }

        return Task.CompletedTask;
    }
}
