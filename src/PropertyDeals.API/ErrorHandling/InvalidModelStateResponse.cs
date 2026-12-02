using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace PropertyDeals.API.ErrorHandling;

/// <summary>
/// Builds the 400 response for requests that fail model binding (unreadable JSON, a bad enum in the
/// query string), before FluentValidation runs. It produces the same shape as validation failures
/// from <see cref="GlobalExceptionHandler"/>: camelCase keys and <c>code: "validation.failed"</c>.
/// </summary>
public static class InvalidModelStateResponse
{
    private const string BodyKey = "body";

    public static IActionResult Create(ActionContext context)
    {
        var normalized = new ModelStateDictionary();

        foreach (var (key, entry) in context.ModelState)
        {
            foreach (var error in entry.Errors)
            {
                normalized.AddModelError(NormalizeKey(key), error.ErrorMessage);
            }
        }

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(context.HttpContext, normalized);
        problem.Extensions["code"] = "validation.failed";

        return new BadRequestObjectResult(problem)
        {
            ContentTypes = { "application/problem+json" }
        };
    }

    // "$.status" (JSON body) -> "status"; "Status" (query) -> "status"; "" (empty body) -> "body".
    private static string NormalizeKey(string key)
    {
        var trimmed = key.StartsWith("$.", StringComparison.Ordinal) ? key[2..] : key.TrimStart('$');

        if (trimmed.Length == 0)
        {
            return BodyKey;
        }

        return string.Join('.', trimmed.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
    }
}
