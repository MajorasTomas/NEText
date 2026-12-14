using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using NEText.Web.Models;

namespace NEText.Web.Services;

public class ApiClient
{
    public const long MaxImageBytes = 10 * 1024 * 1024;
    public const int MaxImagesPerMessage = 5;
    public const long MaxVoiceBytes = 5 * 1024 * 1024;
    public const int MaxVoiceDurationMs = 5 * 60 * 1000;
    public const long MaxFileBytes = 25 * 1024 * 1024;
    public const int MaxFilesPerMessage = 5;

    public static readonly IReadOnlyList<string> AllowedFileExtensions =
    [
        ".pdf", ".txt", ".csv", ".md", ".json", ".rtf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
        ".odt", ".ods", ".odp", ".zip", ".7z", ".rar", ".gz"
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;
    private readonly AuthState _auth;
    private readonly SessionManager _sessions;

    public ApiClient(HttpClient http, AuthState auth, SessionManager sessions)
    {
        _http = http;
        _auth = auth;
        _sessions = sessions;
    }

    public Task RegisterAsync(string email, string username, string password) =>
        SendAsync(HttpMethod.Post, "api/auth/register", new { email, username, password });

    public async Task LoginAsync(string email, string password)
    {
        var login = await SendAsync<LoginResponse>(HttpMethod.Post, "api/auth/login", new { email, password });
        _auth.SignIn(login);
    }

    public async Task ChangeUsernameAsync(string username)
    {
        var user = await SendAsync<CurrentUserDto>(HttpMethod.Put, "api/account/username", new { username });
        _auth.UpdateUser(user);
    }

    public async Task ChangePasswordAsync(string currentPassword, string newPassword)
    {
        var session = await SendAsync<LoginResponse>(HttpMethod.Put, "api/account/password", new { currentPassword, newPassword });
        _auth.SignIn(session);
    }

    public async Task UploadAvatarAsync(ImageUpload image)
    {
        using var response = await SendRawAsync(HttpMethod.Put, "api/account/avatar", () => ImageForm(image));
        _auth.UpdateUser((await response.Content.ReadFromJsonAsync<CurrentUserDto>(Json))!);
    }

    public async Task<ConversationDto> UploadGroupAvatarAsync(Guid groupId, ImageUpload image)
    {
        using var response = await SendRawAsync(HttpMethod.Put, $"api/groups/{groupId}/avatar", () => ImageForm(image));
        return (await response.Content.ReadFromJsonAsync<ConversationDto>(Json))!;
    }

    public Task<ConversationDto> RemoveGroupAvatarAsync(Guid groupId) =>
        SendAsync<ConversationDto>(HttpMethod.Delete, $"api/groups/{groupId}/avatar");

    private static MultipartFormDataContent ImageForm(ImageUpload image)
    {
        var part = new ByteArrayContent(image.Content);
        part.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrEmpty(image.ContentType) ? "application/octet-stream" : image.ContentType);
        return new MultipartFormDataContent { { part, "image", image.FileName } };
    }

    public async Task RemoveAvatarAsync()
    {
        var user = await SendAsync<CurrentUserDto>(HttpMethod.Delete, "api/account/avatar");
        _auth.UpdateUser(user);
    }

    public async Task DeleteAccountAsync(string password)
    {
        await SendAsync(HttpMethod.Delete, "api/account", new { password });
        _auth.SignOut();
    }

    public Task<List<BlockedUserDto>> GetBlockedUsersAsync() =>
        SendAsync<List<BlockedUserDto>>(HttpMethod.Get, "api/blocks");

    public Task BlockUserAsync(Guid userId) =>
        SendAsync(HttpMethod.Put, $"api/blocks/{userId}");

    public Task UnblockUserAsync(Guid userId) =>
        SendAsync(HttpMethod.Delete, $"api/blocks/{userId}");

    public Task<List<UserDto>> SearchUsersAsync(string query) =>
        SendAsync<List<UserDto>>(HttpMethod.Get, $"api/users/search?q={Uri.EscapeDataString(query)}");

    public Task<List<FriendDto>> GetFriendsAsync() =>
        SendAsync<List<FriendDto>>(HttpMethod.Get, "api/friends");

    public Task RemoveFriendAsync(Guid userId) =>
        SendAsync(HttpMethod.Delete, $"api/friends/{userId}");

    public Task SendFriendRequestAsync(Guid toUserId) =>
        SendAsync(HttpMethod.Post, "api/friend-requests", new { toUserId });

    public Task<List<FriendRequestDto>> GetIncomingRequestsAsync() =>
        SendAsync<List<FriendRequestDto>>(HttpMethod.Get, "api/friend-requests/incoming");

    public Task<List<FriendRequestDto>> GetOutgoingRequestsAsync() =>
        SendAsync<List<FriendRequestDto>>(HttpMethod.Get, "api/friend-requests/outgoing");

    public Task AcceptRequestAsync(Guid requestId) =>
        SendAsync(HttpMethod.Post, $"api/friend-requests/{requestId}/accept");

    public Task DeclineRequestAsync(Guid requestId) =>
        SendAsync(HttpMethod.Post, $"api/friend-requests/{requestId}/decline");

    public Task CancelRequestAsync(Guid requestId) =>
        SendAsync(HttpMethod.Delete, $"api/friend-requests/{requestId}");

    public Task<List<ConversationDto>> GetConversationsAsync(ConversationType? type = null) =>
        SendAsync<List<ConversationDto>>(HttpMethod.Get, type is null ? "api/conversations" : $"api/conversations?type={type}");

    public Task<ConversationDto> GetConversationAsync(Guid conversationId) =>
        SendAsync<ConversationDto>(HttpMethod.Get, $"api/conversations/{conversationId}");

    public Task<ConversationDto> StartDirectConversationAsync(Guid userId) =>
        SendAsync<ConversationDto>(HttpMethod.Post, "api/conversations", new { userId });

    public Task MarkAsReadAsync(Guid conversationId) =>
        SendAsync(HttpMethod.Post, $"api/conversations/{conversationId}/read");

    public Task<List<MessageDto>> GetMessagesAsync(Guid conversationId, Guid? before = null, int limit = 50) =>
        SendAsync<List<MessageDto>>(HttpMethod.Get,
            $"api/conversations/{conversationId}/messages?limit={limit}" + (before is null ? "" : $"&before={before}"));

    public Task<List<MessageDto>> SearchMessagesAsync(Guid conversationId, string query) =>
        SendAsync<List<MessageDto>>(HttpMethod.Get,
            $"api/conversations/{conversationId}/messages/search?q={Uri.EscapeDataString(query)}");

    public Task<MessageDto> SendMessageAsync(Guid conversationId, string text, Guid? replyToMessageId = null) =>
        SendAsync<MessageDto>(HttpMethod.Post, $"api/conversations/{conversationId}/messages", new { text, replyToMessageId });

    public async Task<MessageDto> SendImagesAsync(Guid conversationId, string? text, IReadOnlyList<ImageUpload> images,
        Guid? replyToMessageId = null)
    {
        using var response = await SendRawAsync(HttpMethod.Post, $"api/conversations/{conversationId}/messages/images", () =>
        {
            var form = new MultipartFormDataContent();
            if (!string.IsNullOrWhiteSpace(text))
            {
                form.Add(new StringContent(text), "text");
            }
            if (replyToMessageId is Guid replyId)
            {
                form.Add(new StringContent(replyId.ToString()), "replyToMessageId");
            }
            foreach (var image in images)
            {
                var part = new ByteArrayContent(image.Content);
                part.Headers.ContentType = new MediaTypeHeaderValue(
                    string.IsNullOrEmpty(image.ContentType) ? "application/octet-stream" : image.ContentType);
                form.Add(part, "images", image.FileName);
            }
            return form;
        });
        return (await response.Content.ReadFromJsonAsync<MessageDto>(Json))!;
    }

    public async Task<MessageDto> SendVoiceAsync(Guid conversationId, byte[] audio, int durationMs, Guid? replyToMessageId = null)
    {
        using var response = await SendRawAsync(HttpMethod.Post, $"api/conversations/{conversationId}/messages/voice", () =>
        {
            var part = new ByteArrayContent(audio);
            part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var form = new MultipartFormDataContent
            {
                { part, "audio", "voice-message" },
                { new StringContent(durationMs.ToString(CultureInfo.InvariantCulture)), "durationMs" }
            };
            if (replyToMessageId is Guid replyId)
            {
                form.Add(new StringContent(replyId.ToString()), "replyToMessageId");
            }
            return form;
        });
        return (await response.Content.ReadFromJsonAsync<MessageDto>(Json))!;
    }

    public async Task<MessageDto> SendFilesAsync(Guid conversationId, string? text, IReadOnlyList<FileUpload> files,
        Guid? replyToMessageId = null)
    {
        using var response = await SendRawAsync(HttpMethod.Post, $"api/conversations/{conversationId}/messages/files", () =>
        {
            var form = new MultipartFormDataContent();
            if (!string.IsNullOrWhiteSpace(text))
            {
                form.Add(new StringContent(text), "text");
            }
            if (replyToMessageId is Guid replyId)
            {
                form.Add(new StringContent(replyId.ToString()), "replyToMessageId");
            }
            foreach (var file in files)
            {
                var part = new ByteArrayContent(file.Content);
                part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                form.Add(part, "files", file.FileName);
            }
            return form;
        });
        return (await response.Content.ReadFromJsonAsync<MessageDto>(Json))!;
    }

    public Task<MessageDto> ForwardMessageAsync(Guid messageId, Guid conversationId) =>
        SendAsync<MessageDto>(HttpMethod.Post, $"api/messages/{messageId}/forward", new { conversationId });

    public Task<MessageDto> PinMessageAsync(Guid messageId) =>
        SendAsync<MessageDto>(HttpMethod.Put, $"api/messages/{messageId}/pin");

    public Task<MessageDto> UnpinMessageAsync(Guid messageId) =>
        SendAsync<MessageDto>(HttpMethod.Delete, $"api/messages/{messageId}/pin");

    public Task<List<MessageDto>> GetPinnedMessagesAsync(Guid conversationId) =>
        SendAsync<List<MessageDto>>(HttpMethod.Get, $"api/conversations/{conversationId}/pins");

    public Task<ConversationDto> MuteAsync(Guid conversationId, int? minutes) =>
        SendAsync<ConversationDto>(HttpMethod.Put, $"api/conversations/{conversationId}/mute", new { minutes });

    public Task<ConversationDto> UnmuteAsync(Guid conversationId) =>
        SendAsync<ConversationDto>(HttpMethod.Delete, $"api/conversations/{conversationId}/mute");

    public Task<MessageDto> CreatePollAsync(Guid conversationId, string question, IReadOnlyList<string> options, bool allowMultiple) =>
        SendAsync<MessageDto>(HttpMethod.Post, $"api/conversations/{conversationId}/polls", new { question, options, allowMultiple });

    public Task<MessageDto> VoteAsync(Guid messageId, IReadOnlyList<Guid> optionIds) =>
        SendAsync<MessageDto>(HttpMethod.Put, $"api/messages/{messageId}/vote", new { optionIds });

    public Task<MessageDto> SetReactionAsync(Guid messageId, string emoji) =>
        SendAsync<MessageDto>(HttpMethod.Put, $"api/messages/{messageId}/reaction", new { emoji });

    public Task<MessageDto> RemoveReactionAsync(Guid messageId) =>
        SendAsync<MessageDto>(HttpMethod.Delete, $"api/messages/{messageId}/reaction");

    public string AbsoluteUrl(string apiPath) => new Uri(_http.BaseAddress!, apiPath).ToString();

    public Task<MessageDto> EditMessageAsync(Guid messageId, string text) =>
        SendAsync<MessageDto>(HttpMethod.Put, $"api/messages/{messageId}", new { text });

    public Task DeleteMessageAsync(Guid messageId) =>
        SendAsync(HttpMethod.Delete, $"api/messages/{messageId}");

    public Task<ConversationDto> CreateGroupAsync(string name, List<Guid> memberIds) =>
        SendAsync<ConversationDto>(HttpMethod.Post, "api/groups", new { name, memberIds });

    public Task<List<GroupMemberDto>> GetGroupMembersAsync(Guid groupId) =>
        SendAsync<List<GroupMemberDto>>(HttpMethod.Get, $"api/groups/{groupId}/members");

    public Task AddGroupMemberAsync(Guid groupId, Guid userId) =>
        SendAsync(HttpMethod.Post, $"api/groups/{groupId}/members", new { userId });

    public Task RemoveGroupMemberAsync(Guid groupId, Guid userId) =>
        SendAsync(HttpMethod.Delete, $"api/groups/{groupId}/members/{userId}");

    public Task ChangeRoleAsync(Guid groupId, Guid userId, ParticipantRole role) =>
        SendAsync(HttpMethod.Put, $"api/groups/{groupId}/members/{userId}/role", new { role });

    public Task SetMyNicknameAsync(Guid groupId, string? nickname) =>
        SendAsync(HttpMethod.Put, $"api/groups/{groupId}/members/me/nickname", new { nickname });

    public Task RenameGroupAsync(Guid groupId, string name) =>
        SendAsync(HttpMethod.Patch, $"api/groups/{groupId}", new { name });

    public async Task<GroupInviteDto?> GetGroupInviteAsync(Guid groupId)
    {
        try
        {
            return await SendAsync<GroupInviteDto>(HttpMethod.Get, $"api/groups/{groupId}/invite");
        }
        catch (ApiException ex) when (ex.StatusCode == StatusCodes.Status404NotFound)
        {
            return null;
        }
    }

    public Task<GroupInviteDto> CreateGroupInviteAsync(Guid groupId) =>
        SendAsync<GroupInviteDto>(HttpMethod.Post, $"api/groups/{groupId}/invite");

    public Task DeleteGroupInviteAsync(Guid groupId) =>
        SendAsync(HttpMethod.Delete, $"api/groups/{groupId}/invite");

    public Task<InvitePreviewDto> GetInvitePreviewAsync(string code) =>
        SendAsync<InvitePreviewDto>(HttpMethod.Get, $"api/invites/{Uri.EscapeDataString(code)}");

    public Task<ConversationDto> JoinByInviteAsync(string code) =>
        SendAsync<ConversationDto>(HttpMethod.Post, $"api/invites/{Uri.EscapeDataString(code)}/join");

    public Task LeaveGroupAsync(Guid groupId) =>
        SendAsync(HttpMethod.Post, $"api/groups/{groupId}/leave");

    public Task DeleteGroupAsync(Guid groupId) =>
        SendAsync(HttpMethod.Delete, $"api/groups/{groupId}");

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendRawAsync(method, url, body);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private async Task SendAsync(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendRawAsync(method, url, body);
    }

    private Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string url, object? body) =>
        SendRawAsync(method, url, body is null ? null : () => JsonContent.Create(body, options: Json));

    private async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string url, Func<HttpContent>? content)
    {
        var token = await _sessions.GetAccessTokenAsync();
        var response = await SendOnceAsync(method, url, content, token);

        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && token is not null)
        {
            var renewed = await _sessions.RefreshAsync(token);
            if (renewed is not null)
            {
                response.Dispose();
                response = await SendOnceAsync(method, url, content, renewed);
            }
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        var status = (int)response.StatusCode;
        var message = await ReadErrorMessageAsync(response);
        response.Dispose();

        if (status == StatusCodes.Status401Unauthorized && _auth.IsLoggedIn)
        {
            _auth.SignOut();
        }

        throw new ApiException(status, message);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string url, Func<HttpContent>? content, string? token)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (content is not null)
        {
            request.Content = content();
        }

        try
        {
            return await _http.SendAsync(request);
        }
        catch (HttpRequestException)
        {
            throw new ApiException(0, $"Can't reach the API at {_http.BaseAddress}. Is it running?");
        }
    }

    private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response)
    {
        var fallback = $"Request failed ({(int)response.StatusCode} {response.ReasonPhrase}).";
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>(Json);
            if (problem?.Errors is { Count: > 0 })
            {
                return string.Join(" ", problem.Errors.SelectMany(error => error.Value));
            }
            return problem?.Detail ?? problem?.Title ?? fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private record ProblemDetailsResponse(string? Title, string? Detail, Dictionary<string, string[]>? Errors);
}
