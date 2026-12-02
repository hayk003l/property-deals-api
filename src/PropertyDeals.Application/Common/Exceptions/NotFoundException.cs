namespace PropertyDeals.Application.Common.Exceptions;

public sealed class NotFoundException(string resource, object key) : Exception($"{resource} '{key}' is not found.")
{
    public string Code { get; } = $"{resource.ToLowerInvariant()}.not_found";
}
