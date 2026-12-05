using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.ValueObjects;

namespace PropertyDeals.Application.Auth.Commands.Register;

public sealed class RegisterHandler(IAppDbContext dbContext,
    ITokenService tokenService,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider) : IRequestHandler<RegisterCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        var email = Email.Create(request.Email);

        if (await dbContext.Users.AnyAsync(u => u.Email == email, cancellationToken))
        {
            throw new ConflictException("user.email_taken", "An account with this email already exists.");
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var user = User.Create(email, passwordHasher.Hash(request.Password), RolesEnum.Client, utcNow);

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);

        var issued = AuthTokens.Issue(tokenService, dbContext, user.Id, user.Role, Guid.NewGuid(), utcNow);
        await dbContext.SaveChangesAsync(cancellationToken);

        return issued.Response;
    }
}
