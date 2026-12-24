# Progress evidence

## Home-mode map point search — implemented

### Completed

- Home mode still starts from device GPS when activated.
- Tapping the map in Home mode now uses the tapped point as the search position for `/api/home` and the current-area marker/radius; stop marker taps continue to open stop details instead of moving the search point.
- Clicked-point searches persist across the 15-second home refresh and the location button returns Home mode to device GPS.
- Search point resets when leaving Home mode or starting Home mode again; map-click fallback remains available if the initial GPS lookup fails.

### Verification run

- `dotnet build src\BusOwl.Client\BusOwl.Client.csproj --configuration Release --no-restore` — passed: 0 warnings, 0 errors.
- `git diff --check` — passed.

### Not verified (explicitly unverified)

- Live browser/mobile map-tap positioning in Home mode, repeated taps, stop-popup tap isolation and GPS reset via the location button have not been exercised in a live browser.

## Home picker compact controls — implemented

### Completed

- Reduced the home picker to compact `Set` and `Cancel` actions with stop-search status and errors.
- Map taps continue to move the home centre and refresh stops in the existing home radius; bus-stop markers remain visible on the map.
- Kept home removal available from the menu's home row.

### Verification run

- `dotnet build src\BusOwl.Client\BusOwl.Client.csproj --configuration Release --no-restore` — passed: 0 warnings, 0 errors.

### Not verified (explicitly unverified)

- Live browser/mobile layout, repeated map-tap selection and bus-stop marker rendering have not been exercised.

## Home area feature — implemented

### Completed

- Added shared home/stop contracts: `src\BusOwl.Contracts\HomeContracts.cs`.
- Added geo distance and home-area limits in `src\BusOwl.Domain\GeoMath.cs`:
  - Current-location match radius default 100 m, allowed 25–500 m.
  - Home selection radius allowed 25–1000 m.
- Added TfL StopPoint stop search client `IStopCatalogClient` / `TflStopCatalogClient` with request validation, bus-mode/line filtering, distance calculation, ordering, deduplication and 5-minute in-memory cache.
- Added `IHomeRouteService` / `HomeRouteService`:
  - Searches stops around the current position and the saved home centre.
  - Intersects TfL line IDs and loads matched routes.
  - Keeps only route variants containing an exact saved home stop ID.
  - Includes BODS vehicles whose nearest route stop is at or before the last home stop sequence on that variant, and excludes vehicles without a usable position.
  - Reports unavailable feeds, missing stops, no matching routes and route-load failures without fabricating data.
- Added API endpoints in `src\BusOwl.Api\Program.cs`:
  - `GET /api/stops?lat=&lon=&radius=`
  - `GET /api/home?lat=&lon=&radius=&homeLat=&homeLon=&homeRadius=`
- Added client services and storage:
  - `HomeClient` for the new API endpoints.
  - `BrowserHomeStore` + `wwwroot\js\homeStorage.js` persisting the home centre, radius and extracted stops in browser `localStorage` (`busowl.home.v1`).
  - Home location is not stored server-side.
- Added map interop in `MapInterop` / `wwwroot\js\mapInterop.js` for home and current-radius circles, matched route geometry, home stop markers, picker mode, map-click selection and home bounds fitting.
- Added UI in `Home.razor` and `wwwroot\css\app.css`:
  - First favourite button is dedicated to home; four route favourite slots remain.
  - Home setup panel with current-location button, map picker, radius slider/number input, extracted stop list, Save/Cancel/Remove.
  - Home mode chip, error alert, polling every 15 seconds with device geolocation and `/api/home`, and mode separation from route display.
  - Fit-map label changes to "Fit home area" in home mode.
- Updated `README.md` and `ARCHITECTURE.md` for the home feature, data flow, storage and API surface.

### Tests added/updated

- `tests\BusOwl.Domain.Tests\GeoMathTests.cs`: distance and home-radius rule tests.
- `tests\BusOwl.Api.Tests\TflStopCatalogClientTests.cs`: TfL stop request shape, filtering, ordering, caching and invalid-input tests.
- `tests\BusOwl.Api.Tests\HomeRouteServiceTests.cs`: route intersection/order, home-stop variant filtering, towards-home vehicle filtering, no-match and unavailable-feed behavior, request validation.
- `tests\BusOwl.Api.Tests\HealthEndpointTests.cs`: `/api/stops` and `/api/home` valid/invalid endpoint tests using deterministic stubs.

### Verification run

Commands run on Windows with .NET SDK 11.0.101:

- `dotnet test BusOwl.slnx --configuration Release --no-restore` — passed: Domain 7/7, API 20/20.
- `dotnet build src\BusOwl.Client\BusOwl.Client.csproj --configuration Release --no-restore` — passed: 0 warnings, 0 errors.

### Not verified (explicitly unverified)

- Browser runtime UI checks: map picker click selection, home/picker layer rendering and clearing, route/home layer transitions, popups, fit-home bounds and responsive layout have not been exercised in a live browser in this stage.
- Browser geolocation permission grant, denial, timeout and automatic retry behavior have not been exercised in a live browser/device.
- Installed PWA and mobile/Android/Windows browser checks have not been performed for the home feature.
- Live TfL StopPoint, route and BODS integration through the deployed container/Helm/Harbor environment has not been conducted; automated tests use deterministic fixtures/stubs only.
- Helm/Docker image rebuild/push and ArgoCD deployment verification for these changes have not been performed.
