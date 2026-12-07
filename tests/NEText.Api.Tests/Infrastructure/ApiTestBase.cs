using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using NEText.Api.Dtos;

namespace NEText.Api.Tests.Infrastructure;

public abstract class ApiTestBase
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    protected ApiTestBase(ApiFactory factory)
    {
        Factory = factory;
    }

    protected ApiFactory Factory { get; }

    protected HttpClient Anonymous() => Factory.CreateClient();

    protected async Task<TestUser> CreateUserAsync(string role = "user")
    {
        var username = $"{role}_{Guid.NewGuid():N}"[..Math.Min(role.Length + 13, 32)];
        var email = $"{username}@test.local";
        const string password = "password123";

        var client = Anonymous();
        var register = await client.PostAsJsonAsync("/api/auth/register", new { email, username, password });
        await EnsureStatusAsync(register, HttpStatusCode.Created);

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        var session = await ReadAsync<LoginResponse>(login);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return new TestUser(session.User.Id, username, email, password, session.AccessToken, client);
    }

    protected async Task MakeFriendsAsync(TestUser a, TestUser b)
    {
        var request = await ReadAsync<FriendRequestDto>(
            await a.Client.PostAsJsonAsync("/api/friend-requests", new { toUserId = b.Id }));
        await EnsureStatusAsync(await b.Client.PostAsync($"/api/friend-requests/{request.Id}/accept", null), HttpStatusCode.OK);
    }

    protected async Task<ConversationDto> StartChatAsync(TestUser me, TestUser other)
    {
        return await ReadAsync<ConversationDto>(
            await me.Client.PostAsJsonAsync("/api/conversations", new { userId = other.Id }));
    }

    protected async Task<MessageDto> SendAsync(TestUser sender, Guid conversationId, string text)
    {
        return await ReadAsync<MessageDto>(
            await sender.Client.PostAsJsonAsync($"/api/conversations/{conversationId}/messages", new { text }));
    }

    protected async Task<ConversationDto> CreateGroupAsync(TestUser admin, string name, params TestUser[] members)
    {
        return await ReadAsync<ConversationDto>(
            await admin.Client.PostAsJsonAsync("/api/groups", new { name, memberIds = members.Select(m => m.Id) }));
    }

    protected static async Task<T> GetAsync<T>(TestUser user, string url)
    {
        return await ReadAsync<T>(await user.Client.GetAsync(url));
    }

    protected static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            Assert.Fail($"Expected success but got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    protected static async Task EnsureStatusAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
        {
            Assert.Fail($"Expected {(int)expected} but got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
    }

    protected static async Task<ProblemDetails> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        await EnsureStatusAsync(response, expected);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>(Json))!;
    }

    protected async Task<HubConnection> ConnectToHubAsync(TestUser user)
    {
        var server = Factory.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "hubs/chat"), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(user.Token);
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();

        await connection.StartAsync();
        return connection;
    }
}
