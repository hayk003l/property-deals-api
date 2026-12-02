using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;

namespace PropertyDeals.Application.Common.Behaviors;

public sealed class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger) :
    IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        var startedAt = Stopwatch.GetTimestamp();

        try
        {
            var response = await next(cancellationToken);
            logger.LogInformation("Handled {RequestName} in {ElapsedMs:0} ms", requestName, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            return response;
        }
        catch (Exception exception)
        {
            logger.LogWarning("{RequestName} failed after {ElapsedMs:0} ms with {ExceptionType}", requestName, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, exception.GetType().Name);
            throw;
        }
    }
}
