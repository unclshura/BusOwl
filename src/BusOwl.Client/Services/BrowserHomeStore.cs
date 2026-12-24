using System.Text.Json;
using Microsoft.JSInterop;

namespace BusOwl.Client.Services;

public sealed class BrowserHomeStorageException(string message, JSException innerException)
    : Exception(message, innerException);

public sealed class BrowserHomeStore(IJSRuntime jsRuntime) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    public async Task<HomeLocation?> LoadAsync(CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        string? storedJson;
        try
        {
            storedJson = await module.InvokeAsync<string?>(
                "getHome",
                cancellationToken);
        }
        catch (JSException exception)
        {
            throw new BrowserHomeStorageException(
                "The saved home location could not be read from browser storage.",
                exception);
        }

        if (string.IsNullOrWhiteSpace(storedJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HomeLocation>(storedJson);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The saved home location could not be read.", exception);
        }
    }

    public async Task SaveAsync(
        HomeLocation home,
        CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        var serialized = JsonSerializer.Serialize(home);
        try
        {
            await module.InvokeVoidAsync("setHome", cancellationToken, serialized);
        }
        catch (JSException exception)
        {
            throw new BrowserHomeStorageException(
                "The home location could not be saved to browser storage.",
                exception);
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        try
        {
            await module.InvokeVoidAsync("clearHome", cancellationToken);
        }
        catch (JSException exception)
        {
            throw new BrowserHomeStorageException(
                "The home location could not be removed from browser storage.",
                exception);
        }
    }

    private async ValueTask<IJSObjectReference> GetModuleAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>(
                "import",
                cancellationToken,
                "./js/homeStorage.js");
            return _module;
        }
        catch (JSException exception)
        {
            throw new BrowserHomeStorageException(
                "The home location browser storage module could not be loaded.",
                exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            await _module.DisposeAsync();
        }
    }
}
