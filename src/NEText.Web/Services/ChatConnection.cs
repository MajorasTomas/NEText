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
    public event Func<Task>? Reconnected;
    public event Action? StatusChanged;

    public bool IsLive => _connection?.State == HubConnectionState.Connected;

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
            connection.On("ConversationsChanged", () => RaiseAsync(ConversationsChanged));
            connection.On("FriendsChanged", () => RaiseAsync(FriendsChanged));

            connection.Reconnecting += _ =>
            {
                StatusChanged?.Invoke();
                return Task.CompletedTask;
            };
            connection.Reconnected += async _ =>
            {
                StatusChanged?.Invoke();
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
            StatusChanged?.Invoke();
        }
        finally
        {
            _lock.Release();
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
