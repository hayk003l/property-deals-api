using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace PropertyDeals.API.OpenApi;

/// <summary>
/// Replaces the default title ("PropertyDeals.API | v1") with a readable name and description.
/// The version set by API versioning is kept.
/// </summary>
public sealed class DocumentInfoTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info ??= new OpenApiInfo();
        document.Info.Title = "Property Deals API";
        document.Info.Description =
            "Real estate deals from listing to closing: properties, deal participants, status changes and activity history. " +
            "Errors use RFC 9457 Problem Details with a stable `code`.";

        return Task.CompletedTask;
    }
}
