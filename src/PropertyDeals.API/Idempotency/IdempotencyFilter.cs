using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Options;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Idempotency;

namespace PropertyDeals.API.Idempotency;

public sealed class IdempotencyFilter(IIdempotencyStore store,
    ICurrentUser currentUser,
    ProblemDetailsFactory problemDetailsFactory,
    IUrlHelperFactory urlHelperFactory,
    IOptions<JsonOptions> jsonOptions,
    ILogger<IdempotencyFilter> logger) : IAsyncActionFilter
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotency-Replayed";
    public const int MaxKeyLength = 100;

    private static readonly TimeSpan ProcessingTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CompletedTtl = TimeSpan.FromHours(24);

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var httpContext = context.HttpContext;

        if (!httpContext.Request.Headers.TryGetValue(HeaderName, out var values))
        {
            await next();
            return;
        }

        var idempotencyKey = values.Count == 1 ? values[0] : null;
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > MaxKeyLength)
        {
            context.Result = Problem(httpContext, StatusCodes.Status400BadRequest, "Invalid idempotency key.",
                $"The {HeaderName} header must be a single value of 1 to {MaxKeyLength} characters.", "idempotency.invalid_key");
            return;
        }

        var key = BuildKey(context, idempotencyKey);
        var requestHash = HashArguments(context);

        var existing = await store.TryStartAsync(key, requestHash, ProcessingTtl, httpContext.RequestAborted);

        if (existing is not null)
        {
            context.Result = ResultFor(httpContext, existing, requestHash, key);
            return;
        }

        var executed = await next();

        if (executed.Exception is null && executed.Result is IStatusCodeActionResult { StatusCode: >= 200 and < 300 } success)
        {
            var record = new IdempotencyRecord(requestHash,
                Completed: true,
                StatusCode: success.StatusCode.Value,
                Body: success is ObjectResult { Value: not null } objectResult
                    ? JsonSerializer.Serialize(objectResult.Value, jsonOptions.Value.JsonSerializerOptions)
                    : null,
                Location: BuildLocation(context, executed.Result));

            await store.CompleteAsync(key, record, CompletedTtl, CancellationToken.None);
            return;
        }

        await store.ReleaseAsync(key, CancellationToken.None);
    }

    private IActionResult ResultFor(HttpContext httpContext, IdempotencyRecord existing, string requestHash, string key)
    {
        if (existing.RequestHash != requestHash)
        {
            return Problem(httpContext, StatusCodes.Status422UnprocessableEntity, "Idempotency key reused.",
                $"The {HeaderName} was already used for a different request.", "idempotency.key_reused");
        }

        if (!existing.Completed)
        {
            httpContext.Response.Headers.RetryAfter = "1";
            return Problem(httpContext, StatusCodes.Status409Conflict, "Request in progress.",
                $"A request with the same {HeaderName} is still being processed. Try again shortly.", "idempotency.in_progress");
        }

        logger.LogInformation("Replaying saved response for idempotency key {IdempotencyKey}.", key);

        httpContext.Response.Headers[ReplayedHeaderName] = "true";
        if (existing.Location is not null)
        {
            httpContext.Response.Headers.Location = existing.Location;
        }

        return existing.Body is null
            ? new StatusCodeResult(existing.StatusCode)
            : new ContentResult { StatusCode = existing.StatusCode, Content = existing.Body, ContentType = "application/json; charset=utf-8" };
    }

    private string BuildKey(ActionExecutingContext context, string idempotencyKey)
    {
        var action = context.ActionDescriptor as ControllerActionDescriptor;
        var scope = action is null
            ? context.ActionDescriptor.Id
            : $"{action.ControllerName}:{action.ActionName}".ToLowerInvariant();

        return $"idempotency:{scope}:{currentUser.UserId}:{idempotencyKey}";
    }

    private string HashArguments(ActionExecutingContext context)
    {
        var arguments = context.ActionArguments
            .Where(a => a.Value is not CancellationToken)
            .OrderBy(a => a.Key, StringComparer.Ordinal)
            .ToDictionary(a => a.Key, a => a.Value);

        var json = JsonSerializer.Serialize(arguments, jsonOptions.Value.JsonSerializerOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    private string? BuildLocation(ActionContext context, IActionResult? result)
    {
        var request = context.HttpContext.Request;
        var url = urlHelperFactory.GetUrlHelper(context);

        return result switch
        {
            CreatedAtActionResult created => url.Action(created.ActionName, created.ControllerName, created.RouteValues,
                request.Scheme, request.Host.ToUriComponent()),
            CreatedResult created => created.Location,
            _ => null
        };
    }

    private ObjectResult Problem(HttpContext httpContext, int statusCode, string title, string detail, string code)
    {
        var problem = problemDetailsFactory.CreateProblemDetails(httpContext, statusCode, title, detail: detail);
        problem.Extensions["code"] = code;

        return new ObjectResult(problem) { StatusCode = statusCode };
    }
}
