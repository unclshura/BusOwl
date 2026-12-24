import { Map as MapLibreMap, Marker, NavigationControl, LngLatBounds, Popup, setWorkerUrl } from "../lib/maplibre-gl/maplibre-gl.mjs";

const styleUrl = "https://tiles.openfreemap.org/styles/liberty";
const workerUrl = new URL("../lib/maplibre-gl/maplibre-gl-worker.mjs", import.meta.url);
const routePadding = { top: 150, right: 36, bottom: 170, left: 36 };
const vehicleMovementDurationMs = 2_000;

let map;
let routeData;
let activeVariantId = "inbound";
let statusCallback;
let locationMarker;
let vehicleAnimationFrame;
let vehiclePopup;
let vehiclePopupId;
const vehicleMarkers = new Map();

export async function initialise(containerId, onStatusChanged) {
    if (map) {
        return;
    }

    statusCallback = onStatusChanged;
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
            if (routeData) {
                setRoute(null, activeVariantId);
            }
        });
        map.on("error", event => {
            if (event.error) {
                notifyStatus("Map tiles may be unavailable. Route geometry remains available; check your connection.");
            }
        });
    } catch (error) {
        notifyStatus(error instanceof Error ? error.message : "The map could not be loaded.");
        throw error;
    }
}

export function setRoute(route, variantId) {
    if (route) {
        routeData = route;
    }

    activeVariantId = variantId;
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
        properties: { routeId: routeData.routeId, direction: variant.direction },
        geometry: { type: "MultiLineString", coordinates: getVariantGeometry(variant) }
    });

    map.getSource("route-stops").setData({
        type: "FeatureCollection",
        features: variant.stops.map(stop => ({
            type: "Feature",
            properties: { id: stop.id, name: stop.name, sequence: stop.sequence },
            geometry: { type: "Point", coordinates: [stop.longitude, stop.latitude] }
        }))
    });

    fitRoute();
}

export function fitRoute() {
    const variant = routeData?.variants.find(
        item => (item.variantId ?? item.id) === activeVariantId);
    if (!map || !variant) {
        return;
    }

    const coordinates = getVariantGeometry(variant).flat(1);
    if (coordinates.length === 0) {
        return;
    }

    const bounds = coordinates.reduce(
        (value, coordinate) => value.extend(coordinate),
        new LngLatBounds(coordinates[0], coordinates[0]));
    map.fitBounds(bounds, { padding: routePadding, maxZoom: 14, duration: 500 });
}

function getVariantGeometry(variant) {
    return variant.geometry.map(line => line.map(coordinate =>
        Array.isArray(coordinate)
            ? coordinate
            : [coordinate.longitude, coordinate.latitude]));
}

export function setVehicles(vehicles) {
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
            const element = createVehicleMarkerElement(vehicle);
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

        updateVehicleMarkerElement(entry, vehicle);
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

    const coordinates = [longitude, latitude];
    if (!locationMarker) {
        locationMarker = document.createElement("div");
        locationMarker.className = "user-location-marker";
        locationMarker.setAttribute("aria-label", "Your current location");
        locationMarker.setAttribute("role", "img");
        locationMarker = new Marker({ element: locationMarker });
    }

    locationMarker.setLngLat(coordinates).addTo(map);
    map.flyTo({ center: coordinates, zoom: Math.max(map.getZoom(), 14), duration: 700 });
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
    statusCallback = undefined;
}

function addRouteLayers() {
    map.addSource("route-line", {
        type: "geojson",
        data: { type: "FeatureCollection", features: [] }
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
        paint: { "line-color": "#1769aa", "line-width": 5 }
    });
    map.addSource("route-stops", {
        type: "geojson",
        data: { type: "FeatureCollection", features: [] }
    });
    map.addLayer({
        id: "route-stop-circles",
        type: "circle",
        source: "route-stops",
        paint: {
            "circle-radius": 4,
            "circle-color": "#ffffff",
            "circle-stroke-color": "#1769aa",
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
    map.on("click", "route-stop-circles", event => {
        const feature = event.features?.[0];
        if (!feature) {
            return;
        }

        const coordinates = feature.geometry.coordinates.slice();
        new Popup()
            .setLngLat(coordinates)
            .setText(`${feature.properties.sequence}. ${feature.properties.name}`)
            .addTo(map);
    });
}

function createVehicleMarkerElement(vehicle) {
    const element = document.createElement("button");
    element.type = "button";
    element.className = "bus-marker";
    element.innerHTML = '<span class="bus-marker-face"><span class="bus-marker-route"></span></span>';
    updateVehicleMarkerElement({ element }, vehicle);
    return element;
}

function updateVehicleMarkerElement(entry, vehicle) {
    entry.element.classList.toggle("bus-marker--stale", vehicle.isStale);
    entry.element.querySelector(".bus-marker-route").textContent = vehicle.routeId || "?";
    entry.element.setAttribute(
        "aria-label",
        `Route ${vehicle.routeId || "unknown"} bus ${vehicle.vehicleId}, towards ${vehicle.destination || "destination unavailable"}${vehicle.isStale ? ", stale position" : ""}`);
    entry.element.title = `Route ${vehicle.routeId || "unknown"} · Bus ${vehicle.vehicleId} · ${vehicle.destination || "Destination unavailable"}`;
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

function notifyStatus(status) {
    statusCallback?.invokeMethodAsync("OnStatusChanged", status);
}
