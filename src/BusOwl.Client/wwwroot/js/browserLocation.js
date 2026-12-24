export function getCurrentPosition() {
    return new Promise((resolve, reject) => {
        if (!navigator.geolocation) {
            reject(new Error("Location is not supported by this browser."));
            return;
        }

        navigator.geolocation.getCurrentPosition(
            position => resolve({
                latitude: position.coords.latitude,
                longitude: position.coords.longitude,
                accuracyMeters: position.coords.accuracy
            }),
            error => {
                const message = error.code === error.PERMISSION_DENIED
                    ? "Location permission was denied."
                    : error.code === error.POSITION_UNAVAILABLE
                        ? "Your current location is unavailable."
                        : "The location request timed out.";
                reject(new Error(message));
            },
            { enableHighAccuracy: true, maximumAge: 15000, timeout: 15000 });
    });
}
