# BusOwl architecture

BusOwl is a browser-hosted Blazor WebAssembly PWA backed by an ASP.NET Core minimal API. In production, a single ASP.NET Core container serves both the static client and same-origin API. It is not a MAUI or native Android application.

## System context

```mermaid
flowchart LR
    Browser["Browser / installed PWA"]
    Api["BusOwl ASP.NET Core API"]
    Tfl["TfL route API"]
    Bods["BODS SIRI-VM feed"]
    Tiles["OpenFreeMap style and tiles"]
    Storage["Browser localStorage"]
    Secret["Deployment secret store"]

    Browser -->|"same-origin API, PWA assets"| Api
    Browser -->|"map style and tiles"| Tiles
    Browser -->|"save/load favourites"| Storage
    Api -->|"route search and route sequences"| Tfl
    Api -->|"server-side authenticated vehicle feed"| Bods
    Secret -->|"Bods__ApiKey"| Api
```

The browser never calls BODS directly and never receives the BODS API key. The browser does request map styles/tiles from OpenFreeMap. The route and bus data are rendered on the map with locally bundled MapLibre GL JS.

## Projects and dependencies

```mermaid
flowchart TD
    Client["BusOwl.Client<br/>Blazor WebAssembly PWA"]
    Api["BusOwl.Api<br/>ASP.NET Core API and static host"]
    Contracts["BusOwl.Contracts<br/>shared DTOs"]
    Domain["BusOwl.Domain<br/>interfaces and domain rules"]
    ApiTests["BusOwl.Api.Tests"]
    DomainTests["BusOwl.Domain.Tests"]

    Client --> Contracts
    Client --> Domain
    Api --> Contracts
    Api --> Domain
    ApiTests --> Api
    ApiTests --> Contracts
    DomainTests --> Domain
```

- **Client** contains the Blazor pages and browser-facing services for route search, live vehicles, local favourites, geolocation and JavaScript map interop.
- **API** registers provider clients, in-memory caches and live-vehicle services; maps HTTP endpoints; and serves the published PWA assets from `wwwroot`.
- **Contracts** contains route, stop, geometry and live-vehicle DTOs exchanged between the client and API.
- **Domain** contains service abstractions and small domain rules. It does not own provider HTTP or browser behavior.
- **Tests** use deterministic fixtures and mocked HTTP; automated tests do not depend on live transport services.

All projects target `net11.0`. Nullable reference types are enabled, warnings are treated as errors, and the SDK is pinned in `global.json`.

## Request and data flows

### Route search and route selection

1. The user enters a route number or name in the client.
2. The client calls `GET /api/routes?query=...` on the same origin.
3. `TflRouteCatalogClient` searches TfL's bus line catalogue, caches results in `IMemoryCache` for five minutes and returns route IDs/names.
4. On selection, the client requests `GET /api/routes/{routeId}`. The API fetches TfL's inbound and outbound route sequences, including ordered stops and line geometry, and caches route details for one hour.
5. The client passes the selected route/direction to MapLibre. Route selection updates the map line and stop layers; stop details are shown on selection.

The route ID is validated before provider requests. Provider responses are parsed and checked for usable stop and geometry data. TfL direction names are used for route variants; they are not derived from BODS direction references.

### Live vehicle positions

1. The browser requests `GET /api/vehicles/{routeId}/{variantId}` for the selected route and direction, and repeats the request every 15 seconds.
2. `BodsLiveVehicleService` maintains a process-wide in-memory snapshot and serializes refreshes. The shared BODS request is refreshed at most once per 15-second interval while requests are active.
3. `BodsSiriClient` reads `Bods:ApiKey` from server configuration and requests the London TfL operator (`TFLO`) SIRI-VM feed from BODS. The XML parser prohibits DTD processing, applies document-size limits and drops records with invalid identity, timestamp or coordinates.
4. The service retains the latest acceptable position per operator, published line and vehicle. Missing vehicles stay at their last position for up to three minutes; positions older than one minute are marked stale. Data more than 30 seconds in the future or older than three minutes is discarded.
5. The requested route variant is resolved from its terminal stop reference and/or destination name. Numeric BODS `DirectionRef` is retained as provider metadata and is not interpreted as inbound/outbound. If route evidence is ambiguous or conflicts, the vehicle is omitted rather than assigned an unsafe direction.
6. The API returns a `LiveVehicleFeedDto` and an ETag. The browser sends `If-None-Match` on later polls and reuses its last feed when the API responds `304 Not Modified`.

Vehicle positions are BODS GPS observations, not TfL arrival-prediction coordinates. The map animates marker movement between snapshots and indicates stale vehicles; a failure to refresh is surfaced in the status overlay.

### Browser-only behavior

- Five route/direction favourites are saved in browser `localStorage`; they are not synchronized to a server or account.
- At startup, the client tries saved favourites in slot order and opens the first route/direction TfL can provide. If none are available, it loads Route 1 in London.
- The current device location is requested only after the user activates the location control. The location is used to centre the map and is not sent to the API.
- The map library and its worker are served from bundled static assets. Map styles and tiles are fetched from OpenFreeMap.
- The client includes a PWA manifest and service worker. Offline support for third-party map tiles and live API data is not guaranteed.

## API surface

| Method | Path | Purpose |
| --- | --- | --- |
| `GET` | `/api/routes?query={query}` | Search TfL bus routes |
| `GET` | `/api/routes/{routeId}` | Get route variants, stops and geometry |
| `GET` | `/api/vehicles/{routeId}/{variantId}` | Get current live vehicle feed for `inbound` or `outbound`; supports ETag/304 |
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness probe |

When hosted by the API, all client API calls are same-origin. A narrowly scoped CORS policy exists only for the local split-client development profiles.

## Runtime and deployment

The root `Dockerfile` publishes the API and Blazor client in separate build stages, combines the client assets under the API's published `wwwroot`, then copies the result into the .NET 11 ASP.NET runtime image. The final image runs as the non-root runtime user and listens on port `8080`. The build stage installs `wasm-tools` and Python for the client WebAssembly build; the client disables WebAssembly native exception handling for engines that do not support it.

The Helm chart deploys one application container with a Kubernetes service, health probes, optional Traefik ingress and configurable image pull Secrets. It injects the BODS credential with a Kubernetes `secretKeyRef` as `Bods__ApiKey`; the credential is not a build argument, image layer, chart value or client asset.

Route catalogue and live-feed caches are process-local. With multiple API replicas, each replica has an independent cache and BODS refresh interval; the current chart defaults to one replica. There is no database or distributed cache.

## Boundaries and current non-goals

- No application accounts, authentication, Google OAuth or server-side user data are implemented.
- No nearest-stop selection, arrival predictions, or prediction-based bus ordering are implemented.
- Availability and freshness depend on external TfL/BODS services, browser connectivity and permissions, and map tile delivery.
- A route without current valid BODS records can correctly have no bus markers; the client does not generate substitute positions.
- Production ingress, certificate, cluster Secret wiring, and browser/device-specific behavior are deployment concerns; consult [`doc\progress.md`](doc/progress.md) for what has and has not been verified.
