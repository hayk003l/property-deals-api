using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Exceptions;
using PropertyDeals.Domain.Exceptions.Documents;
using PropertyDeals.Domain.Exceptions.Participants;
using PropertyDeals.Infrastructure.Persistence;

namespace PropertyDeals.API.ErrorHandling;

public sealed class GlobalExceptionHandler(IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            ValidationException validation => CreateValidationProblem(validation),
            DomainValidationException domain => Create(StatusCodes.Status400BadRequest, "Invalid request.", domain.Message, domain.Code),
            NotFoundException notFound => Create(StatusCodes.Status404NotFound, "Resource not found.", notFound.Message, notFound.Code),
            ForbiddenException forbidden => Create(StatusCodes.Status403Forbidden, "Forbidden.", forbidden.Message, forbidden.Code),
            UnauthorizedException unauthorized => Create(StatusCodes.Status401Unauthorized, "Unauthorized.", unauthorized.Message, unauthorized.Code),
            ConflictException conflict => Create(StatusCodes.Status409Conflict, "Conflict.", conflict.Message, conflict.Code),
            ParticipantNotFoundException notFound => Create(StatusCodes.Status404NotFound, "Resource not found.", notFound.Message, notFound.Code),
            InvalidDocumentSizeException size => Create(StatusCodes.Status400BadRequest, "Invalid file size.", size.Message, size.Code),
            DomainException domain => Create(StatusCodes.Status409Conflict, "Business rule violated.", domain.Message, domain.Code),
            // Subclass of DbUpdateException, so it must come before the DbUpdateException cases.
            DbUpdateConcurrencyException
                => Create(StatusCodes.Status409Conflict, "Conflict.",
                    "The resource was changed by another request. Reload it and try again.", "conflict.concurrent_update"),
            // Two CreateDeal requests raced past the handler's check; return the same code that check uses.
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: DatabaseNames.OpenDealPerPropertyIndex } }
                => Create(StatusCodes.Status409Conflict, "Conflict.",
                    "The property already has an open deal.", "deal.property_has_open_deal"),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
                => Create(StatusCodes.Status409Conflict, "Duplicate resource.", "The resource already exists.", "conflict.duplicate"),
            _ => Create(StatusCodes.Status500InternalServerError, "An unexpected error occurred.", null, "server.error")
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = problem.Status!.Value;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        });
    }

    private const string CodeKey = "code";

    private static ProblemDetails Create(int status, string title, string? detail, string code) => new()
    {
        Status = status,
        Title = title,
        Detail = detail,
        Extensions = { [CodeKey] = code }
    };

    private static ProblemDetails CreateValidationProblem(ValidationException validation)
    {
        var errors = validation.Errors
            .GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        return new HttpValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more validation errors occurred.",
            Extensions = { [CodeKey] = "validation.failed" }
        };
    }
}
