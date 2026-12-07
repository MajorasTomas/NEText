namespace NEText.Api.Tests.Infrastructure;

public sealed record TestUser(Guid Id, string Username, string Email, string Password, string Token, HttpClient Client);
