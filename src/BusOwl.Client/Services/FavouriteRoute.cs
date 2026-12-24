namespace BusOwl.Client.Services;

public sealed record FavouriteRoute(
    int SlotNumber,
    string RouteId,
    string VariantId,
    string Destination);
