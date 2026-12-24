using Microsoft.JSInterop;

namespace BusOwl.Client.Services;

public interface IBrowserLocation
{
    ValueTask<BrowserLocationResult> GetCurrentPositionAsync(
        CancellationToken cancellationToken = default);
}

public sealed record BrowserLocationResult(
    double Latitude,
    double Longitude,
    double? AccuracyMeters);

public sealed class BrowserLocation(IJSRuntime jsRuntime) : IBrowserLocation, IAsyncDisposable
{
    private IJSObjectReference? _module;

    public async ValueTask<BrowserLocationResult> GetCurrentPositionAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>(
                "import",
                cancellationToken,
                "./js/browserLocation.js");

            return await _module.InvokeAsync<BrowserLocationResult>(
                "getCurrentPosition",
                cancellationToken);
        }
        catch (JSException)
        {
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (JSException)
            {
                throw;
            }
        }
    }
}
