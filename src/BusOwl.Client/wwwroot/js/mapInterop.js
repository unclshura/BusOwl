import { Map as MapLibreMap, Marker, NavigationControl, LngLatBounds, Popup, setWorkerUrl } from "../lib/maplibre-gl/maplibre-gl.mjs";

const styleUrl = "https://tiles.openfreemap.org/styles/liberty";
const workerUrl = new URL("../lib/maplibre-gl/maplibre-gl-worker.mjs", import.meta.url);
const routePadding = { top: 150, right: 36, bottom: 170, left: 36 };
const vehicleMovementDurationMs = 2_000;
const routeColors = ["#1769aa", "#c2410c", "#15803d", "#7e22ce", "#b91c1c", "#0f766e", "#a21caf", "#4d7c0f"];
const appSourceIds = new Set([
    "route-line",
    "route-stops",
    "home-area",
    "current-area",
    "home-routes-line",
    "home-stops",
    "home-center",
    "picker-area",
    "picker-stops",
    "picker-center"
]);

let map;
let routeData;
let activeVariantId = "inbound";
let statusCallback;
let pickCallback;
let stopSelectionCallback;
let tileStatusCallback;
let tileWarningActive = false;
let locationMarker;
let vehicleAnimationFrame;
let vehiclePopup;
let vehiclePopupId;
let homeViewData;
let homeSearchActive = false;
let homePickerActive = false;
let pickerData;
let lastPickerFlyKey;
const vehicleMarkers = new Map();

export async function initialise(
    containerId,
    onStatusChanged,
    onMapPicked,
    onStopSelected,
    onTileStatusChanged) {
    if (map) {
        return;
    }

    statusCallback = onStatusChanged;
    pickCallback = onMapPicked;
    stopSelectionCallback = onStopSelected;
    tileStatusCallback = onTileStatusChanged;
    tileWarningActive = false;
    setWorkerUrl(workerUrl.href);

    try {
        map = new MapLibreMap({
            container: containerId,
            style: styleUrl,
            center: [-0.1276, 51.5072],
            zoom: 10,
            attributionControl: true
        });
        map.addControl(new NavigationControl({ showCompass: true }), "bottom-right");
        map.on("load", () => {
            addRouteLayers();
            addHomeLayers();
            if (homePickerActive && pickerData) {
                applyPickerData();
            } else if (homeViewData) {
                applyHomeViewData(true);
            } else if (routeData) {
                setRoute(null, activeVariantId);
            }
        });
        map.on("click", event => {
            const stopLayers = [
                "picker-stop-circles",
                "picker-stop-labels",
                "home-stop-circles",
                "home-stop-labels",
                "route-stop-circles",
                "route-stop-labels"
            ].filter(layerId => map.getLayer(layerId));
            const stopFeature = stopLayers.length > 0
                ? map.queryRenderedFeatures(event.point, { layers: stopLayers })[0]
                : undefined;
            if (stopFeature && !homePickerActive && !homeSearchActive) {
                selectStop(stopFeature);
                return;
            }

            if (homePickerActive || homeSearchActive) {
                const { lat, lng } = event.lngLat;
                if (homePickerActive) {
                    pickerData = {
                        latitude: lat,
                        longitude: lng,
                        radiusMeters: pickerData?.radiusMeters ?? 250,
                        stops: []
                    };
                    lastPickerFlyKey = `${lat.toFixed(6)},${lng.toFixed(6)}`;
                    applyPickerData();
                }

                pickCallback?.invokeMethodAsync("OnMapPicked", lat, lng);
                return;
            }

            const { lat, lng } = event.lngLat;
            pickCallback?.invokeMethodAsync("OnMapPicked", lat, lng);
        });
        map.on("error", event => {
            if (!event.error || isAbortError(event.error)) {
                return;
            }

            if (event.sourceId && appSourceIds.has(event.sourceId)) {
                console.error("BusOwl map layer error", event.sourceId, event.error);
                return;
            }

            console.warn("BusOwl map tile or style error", event.sourceId ?? "style", event.error);
            setTileWarning(true);
        });
        map.on("sourcedata", event => {
            if (tileWarningActive && event.tile?.state === "loaded") {
                setTileWarning(false);
            }
        });
    } catch (error) {
        notifyStatus(error instanceof Error ? error.message : "The map could not be loaded.");
        throw error;
    }
}

export function setHomeSearchActive(active) {
    homeSearchActive = Boolean(active);
}

export function setRoute(route, variantId) {
    if (route) {
        routeData = route;
    }

    activeVariantId = variantId;
    homeViewData = undefined;
    homeSearchActive = false;
    homePickerActive = false;
    pickerData = undefined;
    lastPickerFlyKey = undefined;
    clearHomeLayers();
    clearPickerLayers();
    if (!map || !routeData || !map.getSource("route-line") || !map.getSource("route-stops")) {
        return;
    }

    const variant = routeData.variants.find(item => (item.variantId ?? item.id) === variantId);
    if (!variant) {
        notifyStatus("That route direction is not available in the route data.");
        return;
    }

    map.getSource("route-line").setData({
        type: "Feature",
        properties: {
            routeId: routeData.routeId,
            direction: variant.direction,
            color: getRouteColor(routeData.routeId)
        },
        geometry: { type: "MultiLineString", coordinates: getVariantGeometry(variant) }
    });

    map.getSource("route-stops").setData({
        type: "FeatureCollection",
        features: variant.stops.map(stop => ({
            type: "Feature",
            properties: {
                id: stop.stopId ?? stop.id,
                name: stop.name,
                sequence: stop.sequence,
                color: getRouteColor(routeData.routeId)
            },
            geometry: { type: "Point", coordinates: [stop.longitude, stop.latitude] }
        }))
    });

    fitRoute();
}

export function setHomeView(
    currentLatitude,
    currentLongitude,
    currentRadiusMeters,
    homeLatitude,
    homeLongitude,
    homeRadiusMeters,
    homeStops,
    routes,
    fit = true) {
    homeViewData = {
        currentLatitude,
        currentLongitude,
        currentRadiusMeters,
        homeLatitude,
        homeLongitude,
        homeRadiusMeters,
        homeStops: Array.isArray(homeStops) ? homeStops : [],
        routes: Array.isArray(routes) ? routes : []
    };
    homeSearchActive = true;
    homePickerActive = false;
    pickerData = undefined;
    lastPickerFlyKey = undefined;
    clearPickerLayers();
    clearRouteLayers();
    if (!map || !map.getSource("home-routes-line")) {
        return;
    }

    applyHomeViewData(fit);
}

export function setHomePicker(active, latitude, longitude, radiusMeters, stops) {
    homePickerActive = Boolean(active);
    if (!homePickerActive) {
        pickerData = undefined;
        lastPickerFlyKey = undefined;
        clearPickerLayers();
        return;
    }

    const hasCenter = Number.isFinite(latitude) && Number.isFinite(longitude);
    pickerData = {
        latitude: hasCenter ? latitude : undefined,
        longitude: hasCenter ? longitude : undefined,
        radiusMeters: Number.isFinite(radiusMeters) ? radiusMeters : 250,
        stops: Array.isArray(stops) ? stops : []
    };
    if (!map || !map.getSource("picker-area")) {
        return;
    }

    clearRouteLayers();
    clearHomeLayers();
    applyPickerData();
    if (hasCenter) {
        const flyKey = `${latitude.toFixed(6)},${longitude.toFixed(6)}`;
        if (flyKey !== lastPickerFlyKey) {
            lastPickerFlyKey = flyKey;
            map.flyTo({ center: [longitude, latitude], zoom: Math.max(map.getZoom(), 13), duration: 500 });
        }
    }
}

export function fitRoute() {
    if (!map) {
        return;
    }

    if (homeViewData) {
        fitHomeBounds(homeViewData.bounds ?? []);
        return;
    }

    const variant = routeData?.variants.find(
        item => (item.variantId ?? item.id) === activeVariantId);
    if (!variant) {
        return;
    }

    const coordinates = getVariantGeometry(variant).flat(1);
    if (coordinates.length === 0) {
        return;
    }

    fitHomeBounds(coordinates);
}

function fitHomeBounds(coordinates) {
    if (!map || coordinates.length === 0) {
        return;
    }

    const bounds = coordinates.reduce(
        (value, coordinate) => value.extend(coordinate),
        new LngLatBounds(coordinates[0], coordinates[0]));
    map.fitBounds(bounds, { padding: routePadding, maxZoom: 15, duration: 500 });
}

function getVariantGeometry(variant) {
    return (variant.geometry ?? []).map(line => (line ?? []).map(coordinate =>
        Array.isArray(coordinate)
            ? coordinate
            : [coordinate.longitude, coordinate.latitude])
        .filter(coordinate =>
            Array.isArray(coordinate) &&
            Number.isFinite(coordinate[0]) &&
            Number.isFinite(coordinate[1])));
}

function getRouteColor(routeId) {
    let hash = 2166136261;
    for (let index = 0; index < routeId.length; index += 1) {
        hash ^= routeId.charCodeAt(index);
        hash = Math.imul(hash, 16777619);
    }

    return routeColors[(hash >>> 0) % routeColors.length];
}

export function setVehicles(vehicles, selectedVariantId) {
    if (!map) {
        return;
    }

    const updatedVehicleIds = new Set();
    const startedAt = performance.now();
    for (const vehicle of vehicles) {
        if (typeof vehicle.vehicleId !== "string" ||
            !vehicle.vehicleId ||
            !Number.isFinite(vehicle.latitude) ||
            !Number.isFinite(vehicle.longitude)) {
            continue;
        }

        updatedVehicleIds.add(vehicle.vehicleId);
        const target = [vehicle.longitude, vehicle.latitude];
        let entry = vehicleMarkers.get(vehicle.vehicleId);
        if (!entry) {
            const element = createVehicleMarkerElement(vehicle, selectedVariantId);
            const marker = new Marker({
                element,
                anchor: "center",
                rotationAlignment: "map"
            })
                .setLngLat(target)
                .setRotation(getVehicleBearing(vehicle))
                .addTo(map);
            entry = {
                marker,
                element,
                vehicle,
                from: target,
                to: target,
                startedAt,
                duration: 0
            };
            vehicleMarkers.set(vehicle.vehicleId, entry);
            element.addEventListener("click", event => {
                event.stopPropagation();
                openVehiclePopup(entry);
            });
        } else {
            const current = entry.marker.getLngLat().toArray();
            entry.from = current;
            entry.to = target;
            entry.startedAt = startedAt;
            entry.duration = areCoordinatesDifferent(current, target)
                ? vehicleMovementDurationMs
                : 0;
            entry.vehicle = vehicle;
            entry.marker.setRotation(getVehicleBearing(vehicle));
        }

        updateVehicleMarkerElement(entry, vehicle, selectedVariantId);
        if (vehiclePopupId === vehicle.vehicleId) {
            updateVehiclePopup(entry);
        }
    }

    for (const [vehicleId, entry] of vehicleMarkers) {
        if (updatedVehicleIds.has(vehicleId)) {
            continue;
        }

        if (vehiclePopupId === vehicleId) {
            vehiclePopup?.remove();
            vehiclePopup = undefined;
            vehiclePopupId = undefined;
        }

        entry.marker.remove();
        vehicleMarkers.delete(vehicleId);
    }

    startVehicleAnimation();
}

export function centreOnLocation(latitude, longitude) {
    if (!map) {
        return;
    }

    updateLocationMarker(latitude, longitude);
    map.flyTo({ center: [longitude, latitude], zoom: Math.max(map.getZoom(), 14), duration: 700 });
}

function updateLocationMarker(latitude, longitude) {
    if (!map || !Number.isFinite(latitude) || !Number.isFinite(longitude)) {
        return;
    }

    if (!locationMarker) {
        const element = document.createElement("div");
        element.className = "user-location-marker";
        element.setAttribute("aria-label", "Your current location");
        element.setAttribute("role", "img");
        locationMarker = new Marker({ element });
    }

    locationMarker.setLngLat([longitude, latitude]).addTo(map);
}

export function dispose() {
    if (vehicleAnimationFrame !== undefined) {
        cancelAnimationFrame(vehicleAnimationFrame);
        vehicleAnimationFrame = undefined;
    }
    vehiclePopup?.remove();
    vehiclePopup = undefined;
    vehiclePopupId = undefined;
    for (const entry of vehicleMarkers.values()) {
        entry.marker.remove();
    }
    vehicleMarkers.clear();
    locationMarker?.remove();
    locationMarker = undefined;
    map?.remove();
    map = undefined;
    routeData = undefined;
    homeViewData = undefined;
    homeSearchActive = false;
    pickerData = undefined;
    homePickerActive = false;
    lastPickerFlyKey = undefined;
    statusCallback = undefined;
    pickCallback = undefined;
    tileStatusCallback = undefined;
    tileWarningActive = false;
}

function addRouteLayers() {
    map.addSource("route-line", {
        type: "geojson",
        data: emptyFeatureCollection()
    });
    map.addLayer({
        id: "route-line-casing",
        type: "line",
        source: "route-line",
        layout: { "line-cap": "round", "line-join": "round" },
        paint: { "line-color": "#ffffff", "line-width": 9, "line-opacity": 0.9 }
    });
    map.addLayer({
        id: "route-line",
        type: "line",
        source: "route-line",
        layout: { "line-cap": "round", "line-join": "round" },
        paint: { "line-color": ["get", "color"], "line-width": 5 }
    });
    map.addSource("route-stops", {
        type: "geojson",
        data: emptyFeatureCollection()
    });
    map.addLayer({
        id: "route-stop-circles",
        type: "circle",
        source: "route-stops",
        paint: {
            "circle-radius": 4,
            "circle-color": "#ffffff",
            "circle-stroke-color": ["get", "color"],
            "circle-stroke-width": 2
        }
    });
    map.addLayer({
        id: "route-stop-labels",
        type: "symbol",
        source: "route-stops",
        minzoom: 13,
        layout: {
            "text-field": ["get", "name"],
            "text-size": 11,
            "text-offset": [0, 1.2],
            "text-anchor": "top",
            "text-allow-overlap": false
        },
        paint: {
            "text-color": "#17324d",
            "text-halo-color": "#ffffff",
            "text-halo-width": 1.5
        }
    });
}

function addHomeLayers() {
    map.addSource("home-area", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "home-area-fill",
        type: "fill",
        source: "home-area",
        paint: { "fill-color": "#15803d", "fill-opacity": 0.08 }
    });
    map.addLayer({
        id: "home-area-line",
        type: "line",
        source: "home-area",
        paint: { "line-color": "#15803d", "line-width": 2 }
    });
    map.addSource("current-area", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "current-area-fill",
        type: "fill",
        source: "current-area",
        paint: { "fill-color": "#1677ff", "fill-opacity": 0.08 }
    });
    map.addLayer({
        id: "current-area-line",
        type: "line",
        source: "current-area",
        paint: { "line-color": "#1677ff", "line-width": 2, "line-dasharray": [2, 2] }
    });
    map.addSource("home-routes-line", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "home-routes-line-casing",
        type: "line",
        source: "home-routes-line",
        layout: { "line-cap": "round", "line-join": "round" },
        paint: { "line-color": "#ffffff", "line-width": 9, "line-opacity": 0.9 }
    });
    map.addLayer({
        id: "home-routes-line",
        type: "line",
        source: "home-routes-line",
        layout: { "line-cap": "round", "line-join": "round" },
        paint: { "line-color": ["get", "color"], "line-width": 5 }
    });
    map.addSource("home-stops", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "home-stop-circles",
        type: "circle",
        source: "home-stops",
        paint: {
            "circle-radius": 5,
            "circle-color": "#ffffff",
            "circle-stroke-color": "#15803d",
            "circle-stroke-width": 2.5
        }
    });
    map.addLayer({
        id: "home-stop-labels",
        type: "symbol",
        source: "home-stops",
        minzoom: 14,
        layout: {
            "text-field": ["get", "name"],
            "text-size": 11,
            "text-offset": [0, 1.2],
            "text-anchor": "top",
            "text-allow-overlap": false
        },
        paint: {
            "text-color": "#17324d",
            "text-halo-color": "#ffffff",
            "text-halo-width": 1.5
        }
    });
    map.addSource("home-center", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "home-center-circle",
        type: "circle",
        source: "home-center",
        paint: {
            "circle-radius": 7,
            "circle-color": "#15803d",
            "circle-stroke-color": "#ffffff",
            "circle-stroke-width": 2
        }
    });
    map.addSource("picker-area", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "picker-area-fill",
        type: "fill",
        source: "picker-area",
        paint: { "fill-color": "#d97706", "fill-opacity": 0.1 }
    });
    map.addLayer({
        id: "picker-area-line",
        type: "line",
        source: "picker-area",
        paint: { "line-color": "#d97706", "line-width": 2 }
    });
    map.addSource("picker-stops", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "picker-stop-circles",
        type: "circle",
        source: "picker-stops",
        paint: {
            "circle-radius": 4.5,
            "circle-color": "#ffffff",
            "circle-stroke-color": "#d97706",
            "circle-stroke-width": 2
        }
    });
    map.addLayer({
        id: "picker-stop-labels",
        type: "symbol",
        source: "picker-stops",
        minzoom: 14,
        layout: {
            "text-field": ["get", "name"],
            "text-size": 11,
            "text-offset": [0, 1.2],
            "text-anchor": "top",
            "text-allow-overlap": false
        },
        paint: {
            "text-color": "#17324d",
            "text-halo-color": "#ffffff",
            "text-halo-width": 1.5
        }
    });
    map.addSource("picker-center", { type: "geojson", data: emptyFeatureCollection() });
    map.addLayer({
        id: "picker-center-circle",
        type: "circle",
        source: "picker-center",
        paint: {
            "circle-radius": 7,
            "circle-color": "#d97706",
            "circle-stroke-color": "#ffffff",
            "circle-stroke-width": 2
        }
    });
}

function applyHomeViewData(fit) {
    if (!map || !homeViewData || !map.getSource("home-routes-line")) {
        return;
    }

    const {
        currentLatitude,
        currentLongitude,
        currentRadiusMeters,
        homeLatitude,
        homeLongitude,
        homeRadiusMeters,
        homeStops,
        routes
    } = homeViewData;
    const routeFeatures = [];
    const boundsCoordinates = [];
    routes.forEach(route => {
        const color = getRouteColor(route.routeId);
        for (const variant of route.variants ?? []) {
            const lines = getVariantGeometry(variant);
            const coordinates = lines.flat(1);
            if (coordinates.length === 0) {
                continue;
            }

            routeFeatures.push({
                type: "Feature",
                properties: { routeId: route.routeId, direction: variant.direction, color },
                geometry: { type: "MultiLineString", coordinates: lines }
            });
            boundsCoordinates.push(...coordinates);
        }
    });

    const homeArea = createCirclePolygon(homeLatitude, homeLongitude, homeRadiusMeters);
    const currentArea = createCirclePolygon(currentLatitude, currentLongitude, currentRadiusMeters);
    if (homeArea) {
        boundsCoordinates.push(...homeArea.coordinates[0]);
    }
    if (currentArea) {
        boundsCoordinates.push(...currentArea.coordinates[0]);
    }

    const stopFeatures = homeStops
        .filter(stop => Number.isFinite(stop.latitude) && Number.isFinite(stop.longitude))
        .map(stop => {
            boundsCoordinates.push([stop.longitude, stop.latitude]);
            return {
                type: "Feature",
                properties: {
                    id: stop.stopId,
                    name: stop.name,
                    lines: (stop.lineIds ?? []).join(", ")
                },
                geometry: { type: "Point", coordinates: [stop.longitude, stop.latitude] }
            };
        });

    homeViewData.bounds = boundsCoordinates;
    setSourceData("home-routes-line", { type: "FeatureCollection", features: routeFeatures });
    setSourceData("home-stops", { type: "FeatureCollection", features: stopFeatures });
    setSourceData("home-area", featureCollection(homeArea
        ? { type: "Feature", properties: {}, geometry: homeArea }
        : undefined));
    setSourceData("current-area", featureCollection(currentArea
        ? { type: "Feature", properties: {}, geometry: currentArea }
        : undefined));
    setSourceData("home-center", featureCollection(
        Number.isFinite(homeLatitude) && Number.isFinite(homeLongitude)
            ? {
                type: "Feature",
                properties: {},
                geometry: { type: "Point", coordinates: [homeLongitude, homeLatitude] }
            }
            : undefined));
    updateLocationMarker(currentLatitude, currentLongitude);

    if (fit) {
        fitHomeBounds(boundsCoordinates);
    }
}

function applyPickerData() {
    if (!map || !pickerData || !map.getSource("picker-area")) {
        return;
    }

    const { latitude, longitude, radiusMeters, stops } = pickerData;
    const hasCenter = Number.isFinite(latitude) && Number.isFinite(longitude);
    const area = hasCenter ? createCirclePolygon(latitude, longitude, radiusMeters) : undefined;
    setSourceData("picker-area", featureCollection(area
        ? { type: "Feature", properties: {}, geometry: area }
        : undefined));
    setSourceData("picker-center", featureCollection(hasCenter
        ? {
            type: "Feature",
            properties: {},
            geometry: { type: "Point", coordinates: [longitude, latitude] }
        }
        : undefined));
    setSourceData("picker-stops", {
        type: "FeatureCollection",
        features: stops
            .filter(stop => Number.isFinite(stop.latitude) && Number.isFinite(stop.longitude))
            .map(stop => ({
                type: "Feature",
                properties: {
                    id: stop.stopId,
                    name: stop.name,
                    lines: (stop.lineIds ?? []).join(", ")
                },
                geometry: { type: "Point", coordinates: [stop.longitude, stop.latitude] }
            }))
    });
}

function clearRouteLayers() {
    setSourceData("route-line", emptyFeatureCollection());
    setSourceData("route-stops", emptyFeatureCollection());
}

function clearHomeLayers() {
    for (const sourceId of ["home-area", "current-area", "home-routes-line", "home-stops", "home-center"]) {
        setSourceData(sourceId, emptyFeatureCollection());
    }
}

function clearPickerLayers() {
    for (const sourceId of ["picker-area", "picker-center", "picker-stops"]) {
        setSourceData(sourceId, emptyFeatureCollection());
    }
}

function setSourceData(sourceId, data) {
    const source = map?.getSource(sourceId);
    if (source) {
        source.setData(data);
    }
}

function emptyFeatureCollection() {
    return { type: "FeatureCollection", features: [] };
}

function featureCollection(feature) {
    return feature
        ? { type: "FeatureCollection", features: [feature] }
        : emptyFeatureCollection();
}

function createCirclePolygon(latitude, longitude, radiusMeters) {
    if (!Number.isFinite(latitude) ||
        !Number.isFinite(longitude) ||
        !Number.isFinite(radiusMeters) ||
        radiusMeters <= 0) {
        return undefined;
    }

    const steps = 64;
    const metersPerDegreeLatitude = 111_320;
    const metersPerDegreeLongitude = Math.max(
        1,
        111_320 * Math.cos(latitude * Math.PI / 180));
    const deltaLatitude = radiusMeters / metersPerDegreeLatitude;
    const deltaLongitude = radiusMeters / metersPerDegreeLongitude;
    const ring = [];
    for (let index = 0; index <= steps; index += 1) {
        const angle = (2 * Math.PI * index) / steps;
        ring.push([
            longitude + deltaLongitude * Math.cos(angle),
            latitude + deltaLatitude * Math.sin(angle)
        ]);
    }

    return { type: "Polygon", coordinates: [ring] };
}

function selectStop(feature) {
    if (homePickerActive) {
        return;
    }

    if (!feature) {
        return;
    }

    const stopId = feature.properties?.id;
    const name = feature.properties?.name;
    if (typeof stopId === "string" && stopId && typeof name === "string" && name) {
        const callback = stopSelectionCallback?.invokeMethodAsync(
            "OnStopSelected",
            stopId,
            name);
        callback?.catch(error => notifyStatus(
            error instanceof Error ? error.message : "The departures panel could not be opened."));
    }
}

function createVehicleMarkerElement(vehicle, selectedVariantId) {
    const element = document.createElement("button");
    element.type = "button";
    element.className = "bus-marker";
    element.innerHTML = '<span class="bus-marker-face"><span class="bus-marker-route"></span></span>';
    updateVehicleMarkerElement({ element }, vehicle, selectedVariantId);
    return element;
}

function updateVehicleMarkerElement(entry, vehicle, selectedVariantId) {
    entry.element.classList.toggle("bus-marker--stale", vehicle.isStale);
    entry.element.classList.toggle(
        "bus-marker--opposite",
        isOppositeDirection(vehicle, selectedVariantId));
    entry.element.querySelector(".bus-marker-route").textContent = vehicle.routeId || "?";
    entry.element.setAttribute(
        "aria-label",
        `Route ${vehicle.routeId || "unknown"} bus ${vehicle.vehicleId}, towards ${vehicle.destination || "destination unavailable"}${vehicle.isStale ? ", stale position" : ""}`);
    entry.element.title = `Route ${vehicle.routeId || "unknown"} · Bus ${vehicle.vehicleId} · ${vehicle.destination || "Destination unavailable"}`;
}

function isOppositeDirection(vehicle, selectedVariantId) {
    if (typeof selectedVariantId === "string" &&
        selectedVariantId.length > 0 &&
        typeof vehicle.variantId === "string" &&
        vehicle.variantId.length > 0 &&
        vehicle.variantId.toLowerCase() !== selectedVariantId.toLowerCase()) {
        return true;
    }

    // Home mode: use the vehicle's direction from the variant
    if (typeof vehicle.direction === "string" &&
        vehicle.direction.length > 0) {
        return vehicle.direction.toLowerCase() === "outbound";
    }

    return false;
}

function getVehicleBearing(vehicle) {
    return Number.isFinite(vehicle.bearingDegrees) ? vehicle.bearingDegrees : 0;
}

function areCoordinatesDifferent(first, second) {
    return Math.abs(first[0] - second[0]) > 0.000001 ||
        Math.abs(first[1] - second[1]) > 0.000001;
}

function startVehicleAnimation() {
    if (vehicleAnimationFrame === undefined &&
        [...vehicleMarkers.values()].some(entry => entry.duration > 0)) {
        vehicleAnimationFrame = requestAnimationFrame(animateVehicleMarkers);
    }
}

function animateVehicleMarkers(timestamp) {
    let hasActiveMovement = false;
    for (const entry of vehicleMarkers.values()) {
        if (entry.duration <= 0) {
            continue;
        }

        const progress = Math.min(1, (timestamp - entry.startedAt) / entry.duration);
        const easedProgress = progress * progress * (3 - 2 * progress);
        const coordinates = [
            entry.from[0] + (entry.to[0] - entry.from[0]) * easedProgress,
            entry.from[1] + (entry.to[1] - entry.from[1]) * easedProgress
        ];
        entry.marker.setLngLat(coordinates);
        if (vehiclePopupId === entry.vehicle.vehicleId) {
            vehiclePopup?.setLngLat(coordinates);
        }

        if (progress < 1) {
            hasActiveMovement = true;
        } else {
            entry.duration = 0;
            entry.from = entry.to;
        }
    }

    if (hasActiveMovement) {
        vehicleAnimationFrame = requestAnimationFrame(animateVehicleMarkers);
    } else {
        vehicleAnimationFrame = undefined;
    }
}

function openVehiclePopup(entry) {
    vehiclePopup?.remove();
    vehiclePopupId = entry.vehicle.vehicleId;
    vehiclePopup = new Popup({ offset: 18 })
        .setLngLat(entry.marker.getLngLat())
        .setDOMContent(createVehiclePopupContent(entry.vehicle))
        .addTo(map);
}

function updateVehiclePopup(entry) {
    vehiclePopup
        ?.setLngLat(entry.marker.getLngLat())
        .setDOMContent(createVehiclePopupContent(entry.vehicle));
}

function createVehiclePopupContent(vehicle) {
    const recordedAt = Date.parse(vehicle.recordedAtUtc);
    const ageSeconds = Number.isFinite(recordedAt)
        ? Math.max(0, Math.floor((Date.now() - recordedAt) / 1000))
        : null;
    const ageLabel = ageSeconds === null
        ? "recorded time unavailable"
        : ageSeconds < 60
            ? `${ageSeconds}s ago`
            : `${Math.floor(ageSeconds / 60)}m ago`;
    const content = document.createElement("div");
    content.className = "vehicle-popup";
    content.textContent = [
        `Bus ${vehicle.vehicleId}`,
        vehicle.destination || "Destination unavailable",
        `${vehicle.isStale ? "STALE · " : ""}GPS observed ${ageLabel}`
    ].join("\n");
    return content;
}

function isAbortError(error) {
    return error.name === "AbortError" ||
        /aborted|cancelled|canceled/i.test(String(error.message ?? ""));
}

function setTileWarning(unavailable) {
    if (tileWarningActive === unavailable) {
        return;
    }

    tileWarningActive = unavailable;
    tileStatusCallback?.invokeMethodAsync("OnTileStatusChanged", unavailable);
}

function notifyStatus(status) {
    statusCallback?.invokeMethodAsync("OnStatusChanged", status);
}
