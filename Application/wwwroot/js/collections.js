const preloadMargin = 150;

export { afterPaint } from "./selection-transfer.js";

export function observeSidebar(callback) {
    const sidebar = document.querySelector(".sidebar");
    let frame = 0;
    let previous = "";
    let pending = false;
    let disconnected = false;

    function schedule() {
        if (!frame && !disconnected) frame = requestAnimationFrame(report);
    }

    async function report() {
        frame = 0;
        if (pending || disconnected) return;
        const bounds = sidebar.getBoundingClientRect();
        const top = Math.max(0, bounds.top);
        const bottom = Math.min(window.innerHeight, bounds.bottom);
        const nearby = [];
        if (bottom > top) {
            for (const row of sidebar.querySelectorAll("[data-collection-id]")) {
                if (!row.getClientRects().length) continue;
                const position = row.getBoundingClientRect();
                const distance = Math.max(top - position.bottom, position.top - bottom, 0);
                if (distance <= preloadMargin) nearby.push({ id: Number(row.dataset.collectionId), distance });
            }
        }
        const ids = nearby.sort((a, b) => a.distance - b.distance).map(row => row.id);
        const key = ids.join(",");
        if (key === previous) return;

        previous = key;
        pending = true;
        try {
            await callback.invokeMethodAsync("SetNearbyCollections", ids);
        } catch (error) {
            if (!disconnected) console.error("Could not update collection preloading.", error);
        } finally {
            pending = false;
            schedule();
        }
    }

    const resize = new ResizeObserver(schedule);
    resize.observe(sidebar);
    const changes = new MutationObserver(schedule);
    changes.observe(sidebar, { childList: true, subtree: true, attributes: true, attributeFilter: ["class"] });
    window.addEventListener("scroll", schedule, { capture: true, passive: true });
    window.addEventListener("resize", schedule);
    schedule();

    return {
        disconnect() {
            disconnected = true;
            cancelAnimationFrame(frame);
            resize.disconnect();
            changes.disconnect();
            window.removeEventListener("scroll", schedule, true);
            window.removeEventListener("resize", schedule);
        }
    };
}

export function focusResult(folderIndex, linkIndex) {
    const panel = document.getElementById("selected-collection");
    const folder = panel?.querySelectorAll(".window-list > .window")[folderIndex];
    const target = folderIndex < 0 ? panel?.querySelector("h1") :
        linkIndex < 0 ? folder : folder?.querySelectorAll(".tab-list > .tab")[linkIndex];
    if (!target) return;
    target.tabIndex = -1;
    target.focus({ preventScroll: true });
    target.scrollIntoView({ block: "center" });
}
