# NEText
messenger app

## Running locally

Requirements: .NET 10 SDK, Docker Desktop, `dotnet-ef` tool (`dotnet tool install --global dotnet-ef`).

One-time setup: the JWT signing key is kept in user-secrets (outside the repo). Any random string of 32+ characters works:

```bash
dotnet user-secrets set "Jwt:Key" "<at least 32 random characters>" --project src/NEText.Api
```

```bash
# 1. Start PostgreSQL (in Docker)
docker compose up -d

# 2. Create/update the database tables (needed after pulling new migrations)
dotnet ef database update --project src/NEText.Api

# 3. Run the API -> http://localhost:5180
dotnet run --project src/NEText.Api

# 4. In a second terminal, run the website -> http://localhost:5200
dotnet run --project src/NEText.Web
```

The website (`src/NEText.Web`) is a Blazor Server app that talks to the API. The API address is set in `src/NEText.Web/appsettings.json` (`Api:BaseUrl`). New messages, edits and group changes arrive instantly over a SignalR connection to the API (`Services/ChatConnection.cs`); the dot in the top bar shows whether it is live. After a dropped connection reconnects, the chat page reloads its data once so nothing is missed.

API documentation (Development only): http://localhost:5180/swagger lists every endpoint and lets you try them. Log in with `POST /api/auth/login`, copy the `accessToken`, click **Authorize** and paste it to call the protected endpoints. The raw OpenAPI document is at http://localhost:5180/openapi/v1.json.

Testing: import `postman/NEText.postman_collection.json` into Postman. Register, then Login (saves the token used by all other requests).

Stop the database with `docker compose down` (data is kept). `docker compose down -v` deletes all data.

## Sessions

Login returns a short-lived `accessToken` (15 minutes, sent as `Authorization: Bearer ...`) and a long-lived `refreshToken` (30 days). When the access token expires, `POST /api/auth/refresh` with the refresh token returns a new pair; the old refresh token stops working 30 seconds later. `POST /api/auth/logout` ends the session. Refresh tokens are stored only as SHA-256 hashes.

Every access token carries the user's security stamp. Changing the password or deleting the account replaces the stamp, so all existing tokens stop working immediately and all refresh tokens are revoked.

Deleting an account keeps the user row with an anonymous `deleted-user-...` name, so other people's chat history stays readable. Friendships, requests, blocks and group memberships are removed; the email and username become free to register again.

## Images

`POST /api/conversations/{id}/messages/images` takes `multipart/form-data` with 1-5 files in `images` (JPEG, PNG, GIF or WebP, max 10 MB each) and an optional `text`. The API checks the real file content, applies the photo's rotation, removes metadata such as GPS location by re-encoding, scales images down to at most 2048 px and makes a 480 px thumbnail. Files are saved in `src/NEText.Api/uploads/` (configurable with `Storage:Path`; not committed).

Each message returns its `attachments` with a `url` and `thumbnailUrl`. These are signed links (`?expires=...&sig=...`) that work without a login token, so `<img>` tags can use them; they expire after 1-2 hours and every message load returns fresh ones. Deleting a message or a group deletes its files.

In Postman, run Send images, pick a file for the `images` key, then Get image shows the stored picture.

## Files

`POST /api/conversations/{id}/messages/files` takes 1-5 files in `files` (max 25 MB each). Only document and archive types are accepted (PDF, Office/OpenDocument, TXT, CSV, MD, JSON, RTF, ZIP, 7Z, RAR, GZ). Files are always downloaded (`Content-Disposition: attachment`) and served with `nosniff` and a sandboxing `Content-Security-Policy`, so an uploaded file can never run as a web page on the API's address.

## Link previews

When a message contains a link, the API saves the message first and then a background worker (`LinkPreviewWorker`) fetches the page, reads its title, description and `og:image`, and pushes the preview with a `MessageUpdated` event. Sending is never slowed down by a slow website.

Fetching URLs that users type is risky: someone could post `http://169.254.169.254/` or `http://localhost:5432/` to make the server talk to things inside its own network (this is called SSRF). `HttpLinkPreviewFetcher` resolves the host name itself and refuses to connect unless every address is public, also after redirects, and limits time (10 s), redirects (3) and download size (512 KB of HTML, 5 MB per image). Preview images are re-encoded like uploaded photos.

## Real-time updates (SignalR)

Logged-in clients connect to the hub at `/hubs/chat` (token as `?access_token=...`, since WebSockets can't send an `Authorization` header). After every change the API pushes an event to everyone involved:

| Event | Payload | Sent when |
|---|---|---|
| `MessageCreated` | `MessageDto` | a message is sent |
| `MessageUpdated` | `MessageDto` | a message is edited or deleted |
| `ConversationsChanged` | none | a chat or group is created, renamed or deleted, members or roles change, or a chat is marked as read |
| `FriendsChanged` | none | a friend request is sent, accepted, declined or cancelled, or a friend is removed |

## Database changes

After changing entities or `AppDbContext`:

```bash
dotnet ef migrations add <DescriptiveName> --project src/NEText.Api --output-dir Data/Migrations
dotnet ef database update --project src/NEText.Api
```

## Tests

Integration tests live in `tests/NEText.Api.Tests` (xUnit). Each run starts the real API in memory and a throwaway PostgreSQL container (Testcontainers), so Docker must be running. Your local database is not touched.

```bash
dotnet test --project tests/NEText.Api.Tests
```
