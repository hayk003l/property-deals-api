namespace PropertyDeals.Application.Abstractions;

public interface IPasswordHasher
{
    string Hash(string password);
    PasswordVerification Verify(string passwordHash, string password);
}

public enum PasswordVerification { Failed, Success, SuccessRehashNeeded };
