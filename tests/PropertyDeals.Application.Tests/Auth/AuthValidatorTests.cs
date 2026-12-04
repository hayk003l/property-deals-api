using PropertyDeals.Application.Auth.Commands.Login;
using PropertyDeals.Application.Auth.Commands.Logout;
using PropertyDeals.Application.Auth.Commands.Refresh;
using PropertyDeals.Application.Auth.Commands.Register;

namespace PropertyDeals.Application.Tests.Auth;

public class AuthValidatorTests
{
    [Fact]
    public void Login_ShortPassword_IsValid()
    {
        var result = new LoginValidator().Validate(new LoginCommand("agent@example.com", "short"));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "Password123!", "Email")]
    [InlineData("not-an-email", "Password123!", "Email")]
    [InlineData("agent@example.com", "", "Password")]
    public void Login_InvalidInput_FailsOnField(string email, string password, string field)
    {
        var result = new LoginValidator().Validate(new LoginCommand(email, password));

        Assert.Contains(result.Errors, e => e.PropertyName == field);
    }

    [Fact]
    public void Login_PasswordOver128_IsInvalid()
    {
        var result = new LoginValidator().Validate(new LoginCommand("agent@example.com", new string('a', 129)));

        Assert.Contains(result.Errors, e => e.PropertyName == "Password");
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void Register_PasswordLength(int length, bool valid)
    {
        var result = new RegisterValidator().Validate(new RegisterCommand("new@example.com", new string('a', length)));

        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void Register_InvalidEmail_IsInvalid()
    {
        var result = new RegisterValidator().Validate(new RegisterCommand("not-an-email", "ClientPass123"));

        Assert.Contains(result.Errors, e => e.PropertyName == "Email");
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Refresh_EmptyToken_IsInvalid(string? token)
    {
        Assert.False(new RefreshTokenValidator().Validate(new RefreshTokenCommand(token!)).IsValid);
    }

    [Fact]
    public void Refresh_TokenOver200_IsInvalid()
    {
        Assert.False(new RefreshTokenValidator().Validate(new RefreshTokenCommand(new string('a', 201))).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Logout_EmptyToken_IsInvalid(string? token)
    {
        Assert.False(new LogoutValidator().Validate(new LogoutCommand(token!)).IsValid);
    }
}
