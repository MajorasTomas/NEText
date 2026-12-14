using NEText.Web.Components;
using NEText.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var apiBaseUrl = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5180/");

builder.Services.AddScoped<AuthState>();
builder.Services.AddScoped<SessionManager>();
builder.Services.AddScoped<ChatConnection>();
builder.Services.AddScoped<ThemeService>();
builder.Services.AddHttpClient(SessionManager.HttpClientName, client => client.BaseAddress = apiBaseUrl);
builder.Services.AddHttpClient<ApiClient>(client => client.BaseAddress = apiBaseUrl);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
