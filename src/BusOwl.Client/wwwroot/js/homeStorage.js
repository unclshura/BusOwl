const storageKey = "busowl.home.v1";

export function getHome() {
    return window.localStorage.getItem(storageKey);
}

export function setHome(serializedHome) {
    window.localStorage.setItem(storageKey, serializedHome);
}

export function clearHome() {
    window.localStorage.removeItem(storageKey);
}
