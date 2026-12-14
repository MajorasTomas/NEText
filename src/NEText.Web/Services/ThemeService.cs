using Microsoft.JSInterop;

namespace NEText.Web.Services;

public class ThemeService : IAsyncDisposable
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    private readonly IJSRuntime _js;
    private IJSObjectReference? _module;

    public ThemeService(IJSRuntime js)
    {
        _js = js;
    }

    public string Preference { get; private set; } = System;

    public string Effective { get; private set; } = Light;

    public bool IsDark => Effective == Dark;

    public event Action? Changed;

    public async Task LoadAsync()
    {
        var module = await GetModuleAsync();
        Preference = await module.InvokeAsync<string>("preference");
        Effective = await module.InvokeAsync<string>("effective");
        Changed?.Invoke();
    }

    public async Task SetAsync(string preference)
    {
        var module = await GetModuleAsync();
        Effective = await module.InvokeAsync<string>("set", preference);
        Preference = preference;
        Changed?.Invoke();
    }

    public Task ToggleAsync() => SetAsync(IsDark ? Light : Dark);

    private async Task<IJSObjectReference> GetModuleAsync() =>
        _module ??= await _js.InvokeAsync<IJSObjectReference>("import", "./theme.js");

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }
}
