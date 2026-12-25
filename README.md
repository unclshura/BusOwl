# BusOwl

BusOwl is a browser-hosted Blazor WebAssembly PWA for exploring London bus routes and their live vehicle positions on a map. Route geometry and ordered stops come from TfL; GPS positions come from the UK Bus Open Data Service (BODS). The BODS API key is used only by the server.

The map lets you search for a route, choose a direction, inspect its stops and bus positions, save four route/direction favourites plus a named home area in browser storage, and centre the map on your device location. The first favourite button is dedicated to home: pick a map position or use the current location, choose a radius, and save the TfL bus stops inside that area. In home mode the app uses the device location and a 100 m radius to find nearby bus stops, matches routes that also serve the saved home stops, and shows those routes with BODS live buses heading towards home. Location access is optional and is required for home mode; coordinates are sent to the same-origin API for stop/route matching and are not stored on the server. This application does not currently provide sign-in, Google OAuth, arrival predictions, or a next-bus recommendation.

## Features

- Search TfL bus routes by route number or name and display available directions, route geometry and stops.
- On startup, load the first available saved route by slot order; if none is saved, open Route 1 in London.
- Dedicate the first favourite button to a saved home area. Set it by tapping the map or using the current location, adjusting a 25–1000 m radius, and reviewing the bus stops found within that radius.
- In home mode, search bus stops within 100 m of the current device location, intersect their routes with the saved home stops, and show matched TfL route geometry and BODS buses heading towards home.
- Display BODS live GPS positions for the selected route and direction, with vehicle details and position age.
- Keep buses at their last reported position when an update is missing; mark them stale after one minute and remove them after three minutes.
- Refresh vehicle data in the browser every 15 seconds. The API shares an in-memory BODS snapshot across requests and the client uses ETags for unchanged responses.
- Use a full-screen MapLibre map with route, stop, vehicle, direction, location and favourite controls.
- Serve the PWA and API from one ASP.NET Core origin in production.

Map tiles use OpenFreeMap's Liberty style. Map data attribution is shown in the app.

## Technology

- .NET 11 (`net11.0`), ASP.NET Core minimal API, and Blazor WebAssembly PWA.
- MapLibre GL JS, bundled locally under `src\BusOwl.Client\wwwroot\lib`.
- TfL public route catalogue API and BODS SIRI-VM feed.
- Docker multi-stage build and an optional Helm deployment under `deploy\helm`.

The solution is split into:

| Project | Responsibility |
| --- | --- |
| `src\BusOwl.Client` | Browser UI, map interop, route/vehicle/home API clients, geolocation and local favourites/home storage |
| `src\BusOwl.Api` | Same-origin API, TfL/BODS provider clients, home stop/route matching, server-side caching and static PWA hosting |
| `src\BusOwl.Contracts` | DTOs shared between the browser, API and domain |
| `src\BusOwl.Domain` | Service abstractions and domain rules |
| `tests\BusOwl.Api.Tests` | Provider parsing, route catalog and live vehicle service tests |
| `tests\BusOwl.Domain.Tests` | Domain tests |

More detail is in [`ARCHITECTURE.md`](ARCHITECTURE.md). Current implementation evidence and checks are tracked in [`doc\progress.md`](doc/progress.md).

## Requirements

- .NET SDK `11.0.101` (the repository pins this SDK in `global.json`).
- For container builds: Docker with BuildKit enabled.
- For Kubernetes deployment: Helm 3 and a cluster configured for the chart's ingress class, TLS issuer and middleware.

## Run locally

Configure the BODS key as an API User Secret. Do not put provider keys in client configuration, static files, tests, logs, or committed files:

```powershell
dotnet user-secrets set "Bods:ApiKey" "<bods-key>" --project src\BusOwl.Api
```

Run the API on its HTTPS development profile:

```powershell
dotnet dev-certs https --trust
dotnet run --project src\BusOwl.Api --launch-profile https
```

In a second terminal, run the client:

```powershell
dotnet run --project src\BusOwl.Client --launch-profile https
```

Open `https://localhost:7136/`. The development client calls the API at `https://localhost:7035/`; the API allows the local client origins defined in `src\BusOwl.Api\Program.cs`. The API exposes `/api/routes`, `/api/routes/{routeId}`, `/api/vehicles/{routeId}/{variantId}`, `/api/stops`, `/api/home`, `/health/live`, `/health/ready` and `/metrics`. In production, the container serves the PWA and API from one origin.

## Build and test

```powershell
dotnet restore BusOwl.slnx
dotnet build BusOwl.slnx --configuration Release --no-restore
dotnet test BusOwl.slnx --configuration Release --no-restore
```

Automated tests use deterministic sanitized fixtures and mocked HTTP; they do not call live transport providers.

## Container

Build the combined API/PWA image locally:

```powershell
docker build --tag busowl:local .
```

The root `Dockerfile` publishes the API and WebAssembly client, puts the client assets in the API's `wwwroot`, and runs the ASP.NET Core image as a non-root user on port `8080`. The build stage installs `wasm-tools` and Python for the WebAssembly compatibility build. The client disables WebAssembly native exception handling for compatibility with browser engines that do not support it.

The repository's `build.bat` builds and pushes `busowl:latest` under the registry/project in the `BINARY_REGISTRY` environment variable. For the Harbor project used by this deployment:

```powershell
$env:BINARY_REGISTRY = "harbor.shaba.uk/rusalka"
docker login harbor.shaba.uk
.\build.bat
```

The script pushes the image; authenticate Docker to the registry first. It does not configure or deploy Kubernetes.

## Kubernetes / Helm

The chart in `deploy\helm` deploys one application container, a ClusterIP service, and an optional Traefik ingress. It defaults to `harbor.shaba.uk/rusalka/busowl:latest` and references an image-pull Secret named `regcred`.

Create the BODS Secret in the same namespace as the release. The default chart values expect Secret `busowl-secrets` with key `Bods__ApiKey`:

```powershell
kubectl create secret generic busowl-secrets `
  --namespace <namespace> `
  --from-literal=Bods__ApiKey=<bods-key>
```

Create the image-pull Secret (`regcred`) in that same namespace as well, or override `imagePullSecrets` in your values file. If your BODS Secret has a different name or key, override `bodsApiKeySecret.name` and `bodsApiKeySecret.key`. The API key is injected into the container as `Bods__ApiKey`; it is not stored in Helm values.

Validate and inspect the rendered chart before deploying:

```powershell
helm lint deploy\helm
helm template busowl deploy\helm --namespace <namespace>
```

The chart defaults to host `busowl.shaba.uk`, ingress class `traefik`, and TLS Secret `tls-busowl-ingress-http`. Confirm the cluster has the configured certificate issuer and HTTPS redirect middleware, and set any environment-specific overrides before installation or upgrade. Packaging is handled by `package.bat`; it does not build or push the application image.

## Operational notes

- The API needs outbound HTTPS access to TfL and BODS. A missing or invalid BODS key makes the live feed unavailable; route search and route geometry use TfL independently.
- Route/vehicle caches are in process memory. The default Helm replica count is one; multiple replicas will each maintain their own cache and fetch schedule.
- `GET /metrics` exposes Prometheus text metrics from OpenTelemetry: ASP.NET Core HTTP server request metrics (`http_server_request_duration_seconds`), process CPU, memory, thread, handle and uptime metrics, .NET runtime GC, JIT, assembly, thread-pool and lock-contention metrics, and BusOwl custom metrics for BODS feed refreshes (`busowl_bods_*`), TfL requests/cache lookups (`busowl_tfl_*`) and home route matching (`busowl_home_*`). Scrape it over the service's HTTP port.
- Provider data and network connectivity determine whether a route has live buses at any given time. The app does not synthesize vehicle positions.
- Browser geolocation requires the user's permission and a secure context. Home mode requests the current position on activation and on each 15-second refresh; if permission is denied or unavailable, the app shows the error and retries automatically. Its behavior, installed-PWA behavior, and mobile/device checks are not assumed to be verified; see [`doc\progress.md`](doc/progress.md) for recorded evidence.
