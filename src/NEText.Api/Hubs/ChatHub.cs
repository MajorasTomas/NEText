using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace NEText.Api.Hubs;

[Authorize]
public class ChatHub : Hub<IChatClient>
{
}
