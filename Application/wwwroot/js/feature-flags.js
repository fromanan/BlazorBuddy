// Hidden browser-local feature flag. Animations stay enabled by default.
try {
    if (localStorage.getItem("blazorBuddy.respectSystemReducedMotion") === "true") {
        document.documentElement.setAttribute("data-respect-system-reduced-motion", "");
    }
} catch {
    // Storage can be unavailable in restricted browsing contexts.
}
