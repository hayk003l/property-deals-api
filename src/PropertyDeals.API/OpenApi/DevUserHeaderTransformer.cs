using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using PropertyDeals.API.Authentication;

namespace PropertyDeals.API.OpenApi;

public sealed class DevUserHeaderTransformer : IOpenApiDocumentTransformer
{
    private const string SchemeId = "DevUser";
    public Task TransformAsync(OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeId] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = DevHeaderAuthenticationHandler.HeaderName,
            Description = "Development only: the id of a seeded user, e.g. 2 for an agent."
        };

        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeId, document)] = [] }];
        return Task.CompletedTask;
    }
}
