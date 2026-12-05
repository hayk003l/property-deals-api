using MediatR;

namespace PropertyDeals.Application.Auth.Commands.Register;

public sealed record RegisterCommand(string Email, string Password) : IRequest<AuthResponse>;
