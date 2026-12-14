const storageKey = 'netext-theme';
const darkQuery = window.matchMedia('(prefers-color-scheme: dark)');

export function preference() {
    return localStorage.getItem(storageKey) || 'system';
}

export function effective() {
    const chosen = preference();
    return chosen === 'system' ? (darkQuery.matches ? 'dark' : 'light') : chosen;
}

export function set(theme) {
    if (theme === 'system') {
        localStorage.removeItem(storageKey);
    } else {
        localStorage.setItem(storageKey, theme);
    }
    document.documentElement.setAttribute('data-bs-theme', effective());
    return effective();
}
