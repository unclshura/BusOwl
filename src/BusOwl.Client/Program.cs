using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using BusOwl.Client;
using BusOwl.Client.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient
{
    BaseAddress = new Uri(
        builder.Configuration["ApiBaseAddress"] ?? builder.HostEnvironment.BaseAddress),
    Timeout = TimeSpan.FromSeconds(10)
});
builder.Services.AddScoped<ApiHealthClient>();
builder.Services.AddScoped<LiveVehicleClient>();
builder.Services.AddScoped<RouteCatalogueClient>();
builder.Services.AddScoped<HomeClient>();
builder.Services.AddScoped<BrowserFavouritesStore>();
builder.Services.AddScoped<BrowserHomeStore>();
builder.Services.AddSingleton<HomeApiState>();
builder.Services.AddScoped<IMapInterop, MapInterop>();
builder.Services.AddScoped<IBrowserLocation, BrowserLocation>();

await builder.Build().RunAsync();
