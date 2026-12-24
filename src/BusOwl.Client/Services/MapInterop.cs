using Microsoft.JSInterop;
using BusOwl.Contracts;

namespace BusOwl.Client.Services;

public interface IMapInterop
{
    ValueTask InitialiseAsync(
        string containerId,
        Func<string, Task> onStatusChanged,
        CancellationToken cancellationToken = default);

    ValueTask SetRouteAsync(
        RouteDetailsDto route,
        string variantId,
        CancellationToken cancellationToken = default);

    ValueTask SetVehiclesAsync(
        IReadOnlyList<LiveVehicleDto> vehicles,
        CancellationToken cancellationToken = default);

    ValueTask FitRouteAsync(CancellationToken cancellationToken = default);

    ValueTask CentreOnLocationAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default);
}

public sealed class MapStatusCallback(Func<string, Task> onStatusChanged)
{
    [JSInvokable]
    public Task OnStatusChanged(string status) => onStatusChanged(status);
}

public sealed class MapInterop(IJSRuntime jsRuntime) : IMapInterop, IAsyncDisposable
{
    private IJSObjectReference? _module;
    private DotNetObjectReference<MapStatusCallback>? _statusCallback;

    public async ValueTask InitialiseAsync(
        string containerId,
        Func<string, Task> onStatusChanged,
        CancellationToken cancellationToken = default)
    {
        try
        {
            _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>(
                "import",
                cancellationToken,
                "./js/mapInterop.js");
            _statusCallback = DotNetObjectReference.Create(new MapStatusCallback(onStatusChanged));

            await _module.InvokeVoidAsync(
                "initialise",
                cancellationToken,
                containerId,
                _statusCallback);
        }
        catch (JSException)
        {
            throw;
        }
    }

    public async ValueTask SetRouteAsync(
        RouteDetailsDto route,
        string variantId,
        CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("setRoute", cancellationToken, route, variantId);
            }
            catch (JSException)
            {
                throw;
            }
        }
    }

    public async ValueTask SetVehiclesAsync(
        IReadOnlyList<LiveVehicleDto> vehicles,
        CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("setVehicles", cancellationToken, vehicles);
            }
            catch (JSException)
            {
                throw;
            }
        }
    }

    public async ValueTask FitRouteAsync(CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("fitRoute", cancellationToken);
            }
            catch (JSException)
            {
                throw;
            }
        }
    }

    public async ValueTask CentreOnLocationAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync(
                    "centreOnLocation",
                    cancellationToken,
                    latitude,
                    longitude);
            }
            catch (JSException)
            {
                throw;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("dispose");
                await _module.DisposeAsync();
            }
            catch (JSException)
            {
                throw;
            }
        }

        _statusCallback?.Dispose();
    }
}
