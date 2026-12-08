namespace NEText.Api.Hubs;

public class PresenceTracker
{
    private readonly Dictionary<Guid, int> _connections = new();
    private readonly Lock _lock = new();

    public bool Connect(Guid userId)
    {
        lock (_lock)
        {
            var count = _connections.GetValueOrDefault(userId) + 1;
            _connections[userId] = count;
            return count == 1;
        }
    }

    public bool Disconnect(Guid userId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(userId, out var count))
            {
                return false;
            }
            if (count > 1)
            {
                _connections[userId] = count - 1;
                return false;
            }
            _connections.Remove(userId);
            return true;
        }
    }

    public bool IsOnline(Guid userId)
    {
        lock (_lock)
        {
            return _connections.ContainsKey(userId);
        }
    }
}
