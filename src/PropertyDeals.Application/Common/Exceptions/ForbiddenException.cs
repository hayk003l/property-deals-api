namespace PropertyDeals.Application.Common.Exceptions;

public sealed class ForbiddenException(string resource, object key) : Exception($"{resource} '{key}' is forbidden.")
{
    public string Code { get; } = $"{resource.ToLowerInvariant()}.forbidden";
}
