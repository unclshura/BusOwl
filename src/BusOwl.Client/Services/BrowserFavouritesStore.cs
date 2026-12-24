using System.Text.Json;
using Microsoft.JSInterop;

namespace BusOwl.Client.Services;

public sealed class BrowserFavouritesStorageException(string message, JSException innerException)
    : Exception(message, innerException);

public sealed class BrowserFavouritesStore(IJSRuntime jsRuntime) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    public async Task<IReadOnlyList<FavouriteRoute?>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        string? storedJson;
        try
        {
            storedJson = await module.InvokeAsync<string?>(
                "getFavourites",
                cancellationToken);
        }
        catch (JSException exception)
        {
            throw new BrowserFavouritesStorageException(
                "The saved favourite routes could not be read from browser storage.",
                exception);
        }

        if (string.IsNullOrWhiteSpace(storedJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<FavouriteRoute?[]>(storedJson) ?? [];
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The saved favourite routes could not be read.", exception);
        }
    }

    public async Task SaveAsync(
        IReadOnlyList<FavouriteRoute> favourites,
        CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        var serialized = JsonSerializer.Serialize(favourites);
        try
        {
            await module.InvokeVoidAsync("setFavourites", cancellationToken, serialized);
        }
        catch (JSException exception)
        {
            throw new BrowserFavouritesStorageException(
                "The favourite routes could not be saved to browser storage.",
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
                "./js/favouritesStorage.js");
            return _module;
        }
        catch (JSException exception)
        {
            throw new BrowserFavouritesStorageException(
                "The favourite routes browser storage module could not be loaded.",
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
