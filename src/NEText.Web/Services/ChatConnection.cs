using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;
using NEText.Web.Models;

namespace NEText.Web.Services;

public class ChatConnection : IAsyncDisposable
{
    private readonly AuthState _auth;
    private readonly SessionManager _sessions;
    private readonly Uri _hubUrl;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private HubConnection? _connection;
    private ConcurrentDictionary<Guid, PresenceDto> _presence = new();

    public ChatConnection(AuthState auth, SessionManager sessions, IConfiguration configuration)
    {
        _auth = auth;
        _sessions = sessions;
        var apiBase = new Uri(configuration["Api:BaseUrl"] ?? "http://localhost:5180/");
        _hubUrl = new Uri(apiBase, "hubs/chat");
    }

    public event Func<MessageDto, Task>? MessageCreated;
    public event Func<MessageDto, Task>? MessageUpdated;
    public event Func<Task>? ConversationsChanged;
    public event Func<Task>? FriendsChanged;
    public event Func<ConversationReadDto, Task>? ConversationRead;
    public event Func<TypingDto, Task>? UserTyping;
    public event Func<Task>? PresenceChanged;
    public event Func<Task>? Reconnected;
    public event Action? StatusChanged;

    public bool IsLive => _connection?.State == HubConnectionState.Connected;

    public PresenceDto? GetPresence(Guid? userId) =>
        userId is Guid id && _presence.TryGetValue(id, out var presence) ? presence : null;

    public bool IsOnline(Guid? userId) => GetPresence(userId)?.IsOnline == true;

    public async Task SendTypingAsync(Guid conversationId)
    {
        if (_connection is { State: HubConnectionState.Connected } connection)
        {
            try
            {
                await connection.SendAsync("Typing", conversationId);
            }
            catch (Exception)
            {
            }
        }
    }

    public async Task StartAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (_connection is not null || !_auth.IsLoggedIn)
            {
                return;
            }

            var connection = new HubConnectionBuilder()
                .WithUrl(_hubUrl, options => options.AccessTokenProvider = () => _sessions.GetAccessTokenAsync())
                .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
                .WithAutomaticReconnect()
                .Build();

            connection.On<MessageDto>("MessageCreated", message => RaiseAsync(MessageCreated, message));
            connection.On<MessageDto>("MessageUpdated", message => RaiseAsync(MessageUpdated, message));
            connection.On("ConversationsChanged", async () =>
            {
                await RaiseAsync(ConversationsChanged);
                _ = RefreshPresenceAsync();
            });
            connection.On("FriendsChanged", async () =>
            {
                await RaiseAsync(FriendsChanged);
                _ = RefreshPresenceAsync();
            });
            connection.On<ConversationReadDto>("ConversationRead", read => RaiseAsync(ConversationRead, read));
            connection.On<TypingDto>("UserTyping", typing => RaiseAsync(UserTyping, typing));
            connection.On<PresenceDto>("PresenceChanged", async presence =>
            {
                _presence[presence.UserId] = presence;
                await RaiseAsync(PresenceChanged);
            });

            connection.Reconnecting += _ =>
            {
                StatusChanged?.Invoke();
                return Task.CompletedTask;
            };
            connection.Reconnected += async connectionId =>
            {
                StatusChanged?.Invoke();
                _ = RefreshPresenceAsync();
                await RaiseAsync(Reconnected);
            };
            connection.Closed += _ =>
            {
                StatusChanged?.Invoke();
                return Task.CompletedTask;
            };

            _connection = connection;
            try
            {
                await connection.StartAsync();
            }
            catch (Exception)
            {
                _connection = null;
                await connection.DisposeAsync();
            }
            StatusChanged?.Invoke();
            await RefreshPresenceAsync();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (_connection is null)
            {
                return;
            }

            await _connection.DisposeAsync();
            _connection = null;
            _presence = new();
            StatusChanged?.Invoke();
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RefreshPresenceAsync()
    {
        if (_connection is not { State: HubConnectionState.Connected } connection)
        {
            return;
        }
        try
        {
            var snapshot = await connection.InvokeAsync<List<PresenceDto>>("GetPresence");
            _presence = new ConcurrentDictionary<Guid, PresenceDto>(snapshot.ToDictionary(p => p.UserId));
            await RaiseAsync(PresenceChanged);
        }
        catch (Exception)
        {
        }
    }

    private static async Task RaiseAsync<T>(Func<T, Task>? handlers, T argument)
    {
        if (handlers is null)
        {
            return;
        }
        foreach (var handler in handlers.GetInvocationList().Cast<Func<T, Task>>())
        {
            await handler(argument);
        }
    }

    private static async Task RaiseAsync(Func<Task>? handlers)
    {
        if (handlers is null)
        {
            return;
        }
        foreach (var handler in handlers.GetInvocationList().Cast<Func<Task>>())
        {
            await handler();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
        _lock.Dispose();
    }
}
