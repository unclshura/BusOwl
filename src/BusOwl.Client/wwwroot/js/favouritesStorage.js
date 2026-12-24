const storageKey = "busowl.favourites.v1";

export function getFavourites() {
    return window.localStorage.getItem(storageKey);
}

export function setFavourites(serializedFavourites) {
    window.localStorage.setItem(storageKey, serializedFavourites);
}
