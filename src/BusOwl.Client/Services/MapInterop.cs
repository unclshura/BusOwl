using Microsoft.JSInterop;
using BusOwl.Contracts;

namespace BusOwl.Client.Services;

public interface IMapInterop
{
    ValueTask InitialiseAsync(
        string containerId,
        Func<string, Task> onStatusChanged,
        Func<double, double, Task> onMapPicked,
        Func<string, string, Task> onStopSelected,
        Func<bool, Task> onTileStatusChanged,
        CancellationToken cancellationToken = default);

    ValueTask SetRouteAsync(
        RouteDetailsDto route,
        string variantId,
        CancellationToken cancellationToken = default);

    ValueTask SetHomeSearchActiveAsync(
        bool active,
        CancellationToken cancellationToken = default);

    ValueTask SetHomeViewAsync(
        double currentLatitude,
        double currentLongitude,
        int currentRadiusMeters,
        double homeLatitude,
        double homeLongitude,
        int homeRadiusMeters,
        IReadOnlyList<BusStopDto> homeStops,
        IReadOnlyList<RouteDetailsDto> routes,
        bool fit = true,
        CancellationToken cancellationToken = default);

    ValueTask SetHomePickerAsync(
        bool active,
        double? latitude,
        double? longitude,
        int radiusMeters,
        IReadOnlyList<BusStopDto> stops,
        CancellationToken cancellationToken = default);

    ValueTask SetVehiclesAsync(
        IReadOnlyList<LiveVehicleDto> vehicles,
        string? selectedVariantId = null,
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

public sealed class MapPickCallback(Func<double, double, Task> onMapPicked)
{
    [JSInvokable]
    public Task OnMapPicked(double latitude, double longitude) =>
        onMapPicked(latitude, longitude);
}

public sealed class MapStopSelectionCallback(Func<string, string, Task> onStopSelected)
{
    [JSInvokable]
    public Task OnStopSelected(string stopId, string name) =>
        onStopSelected(stopId, name);
}

public sealed class MapTileStatusCallback(Func<bool, Task> onTileStatusChanged)
{
    [JSInvokable]
    public Task OnTileStatusChanged(bool tilesUnavailable) =>
        onTileStatusChanged(tilesUnavailable);
}

public sealed class MapInterop(IJSRuntime jsRuntime) : IMapInterop, IAsyncDisposable
{
    private IJSObjectReference? _module;
    private DotNetObjectReference<MapStatusCallback>? _statusCallback;
    private DotNetObjectReference<MapPickCallback>? _pickCallback;
    private DotNetObjectReference<MapStopSelectionCallback>? _stopSelectionCallback;
    private DotNetObjectReference<MapTileStatusCallback>? _tileStatusCallback;

    public async ValueTask InitialiseAsync(
        string containerId,
        Func<string, Task> onStatusChanged,
        Func<double, double, Task> onMapPicked,
        Func<string, string, Task> onStopSelected,
        Func<bool, Task> onTileStatusChanged,
        CancellationToken cancellationToken = default)
    {
        try
        {
            _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>(
                "import",
                cancellationToken,
                "./js/mapInterop.js");
            _statusCallback = DotNetObjectReference.Create(new MapStatusCallback(onStatusChanged));
            _pickCallback = DotNetObjectReference.Create(new MapPickCallback(onMapPicked));
            _stopSelectionCallback = DotNetObjectReference.Create(
                new MapStopSelectionCallback(onStopSelected));
            _tileStatusCallback = DotNetObjectReference.Create(
                new MapTileStatusCallback(onTileStatusChanged));

            await _module.InvokeVoidAsync(
                "initialise",
                cancellationToken,
                containerId,
                _statusCallback,
                _pickCallback,
                _stopSelectionCallback,
                _tileStatusCallback);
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

    public async ValueTask SetHomeSearchActiveAsync(
        bool active,
        CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("setHomeSearchActive", cancellationToken, active);
            }
            catch (JSException)
            {
                throw;
            }
        }
    }

    public async ValueTask SetHomeViewAsync(
        double currentLatitude,
        double currentLongitude,
        int currentRadiusMeters,
        double homeLatitude,
        double homeLongitude,
        int homeRadiusMeters,
        IReadOnlyList<BusStopDto> homeStops,
        IReadOnlyList<RouteDetailsDto> routes,
        bool fit = true,
        CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync(
                    "setHomeView",
                    cancellationToken,
                    currentLatitude,
                    currentLongitude,
                    currentRadiusMeters,
                    homeLatitude,
                    homeLongitude,
                    homeRadiusMeters,
                    homeStops,
                    routes,
                    fit);
            }
            catch (JSException)
            {
                throw;
            }
        }
    }

    public async ValueTask SetHomePickerAsync(
        bool active,
        double? latitude,
        double? longitude,
        int radiusMeters,
        IReadOnlyList<BusStopDto> stops,
        CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync(
                    "setHomePicker",
                    cancellationToken,
                    active,
                    latitude,
                    longitude,
                    radiusMeters,
                    stops);
            }
            catch (JSException)
            {
                throw;
            }
        }
    }

    public async ValueTask SetVehiclesAsync(
        IReadOnlyList<LiveVehicleDto> vehicles,
        string? selectedVariantId = null,
        CancellationToken cancellationToken = default)
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync(
                    "setVehicles",
                    cancellationToken,
                    vehicles,
                    selectedVariantId);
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
        _pickCallback?.Dispose();
        _stopSelectionCallback?.Dispose();
        _tileStatusCallback?.Dispose();
    }
}
