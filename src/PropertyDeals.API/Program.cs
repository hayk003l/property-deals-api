using System.Text.Json.Serialization;
using Amazon.S3;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PropertyDeals.API.Authentication;
using PropertyDeals.API.Authorization;
using PropertyDeals.API.Correlation;
using PropertyDeals.API.ErrorHandling;
using PropertyDeals.API.Health;
using PropertyDeals.API.Idempotency;
using PropertyDeals.API.OpenApi;
using PropertyDeals.Application;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Infrastructure;
using PropertyDeals.Infrastructure.Authentication;
using PropertyDeals.Infrastructure.Persistence;
using PropertyDeals.Infrastructure.Persistence.Seed;
using PropertyDeals.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

builder.Services
    .AddControllers(options =>
    {
        options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        options.AllowInputFormatterExceptionMessages = false;
    })
    .ConfigureApiBehaviorOptions(options =>
        options.InvalidModelStateResponseFactory = InvalidModelStateResponse.Create);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddApplication(configuration["MediatR:LicenseKey"]);
builder.Services.AddInfrastructure(configuration, builder.Environment.IsDevelopment());

builder.Services.AddScoped<CorrelationContext>();
builder.Services.AddScoped<ICorrelationContext>(sp => sp.GetRequiredService<CorrelationContext>());

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddRouting(options => options.LowercaseUrls = true);

builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1);
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddMvc()
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    })
    .AddOpenApi(options => options.Document
        .AddDocumentTransformer<DocumentInfoTransformer>()
        .AddDocumentTransformer<BearerSecuritySchemeTransformer>()
        .AddOperationTransformer<CamelCaseQueryParametersTransformer>());

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
    {
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Value.Issuer,
            ValidAudience = jwt.Value.Audience,
            IssuerSigningKey = jwt.Value.CreateSigningKey(),
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtClaimNames.Subject,
            RoleClaimType = JwtClaimNames.Role
        };
    });

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddAppPolicies();

builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemDetailsAuthorizationResultHandler>();

builder.Services.AddAuthRateLimiting(configuration);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<IdempotencyFilter>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("postgres", tags: [HealthEndpoints.ReadyTag]);

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment() || configuration.GetValue<bool>("OpenApi:Enabled"))
{
    app.MapOpenApi().WithDocumentPerVersion().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        foreach (var description in app.DescribeApiVersions())
        {
            options.SwaggerEndpoint($"/openapi/{description.GroupName}.json", description.GroupName);
        }
    });
}

if (app.Environment.IsDevelopment() || configuration.GetValue<bool>("DemoData:Seed"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
    await DevDataSeeder.SeedAsync(dbContext, passwordHasher, DateTime.UtcNow);
}

if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var storageOptions = scope.ServiceProvider.GetRequiredService<IOptions<StorageOptions>>().Value;
    await DevelopmentBucket.EnsureExistsAsync(scope.ServiceProvider.GetRequiredService<IAmazonS3>(), storageOptions.BucketName);
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();

app.MapControllers();
app.MapHealthEndpoints();

app.Run();

public partial class Program;
