document.addEventListener("dragover", event => {
    if (event.target.closest?.(".import-file-drop") && event.dataTransfer.types.includes("Files"))
        event.preventDefault();
});

document.addEventListener("drop", event => {
    const field = event.target.closest?.(".import-file-drop")?.querySelector("input[type=file]");
    if (!field || !event.dataTransfer.files.length) return;
    event.preventDefault();
    if (field.disabled) return;
    const transfer = new DataTransfer();
    transfer.items.add(event.dataTransfer.files[0]);
    field.files = transfer.files;
    field.dispatchEvent(new Event("change", { bubbles: true }));
});

export function copyText(contents) {
    return navigator.clipboard.writeText(contents);
}

export function afterPaint() {
    return new Promise(resolve => {
        const fallback = setTimeout(resolve, 100);
        requestAnimationFrame(() => requestAnimationFrame(() => {
            clearTimeout(fallback);
            resolve();
        }));
    });
}

export async function writeExport(destination, name, contents, mime) {
    if (destination === "clipboard") {
        await copyText(contents);
        return;
    }
    if (destination === "choose" && typeof window.showSaveFilePicker === "function") {
        let handle;
        try {
            handle = await window.showSaveFilePicker({ suggestedName: name });
        } catch (error) {
            if (error.name === "AbortError") return;
            if (error.name !== "SecurityError" && error.name !== "NotAllowedError") throw error;
        }
        if (handle) {
            const stream = await handle.createWritable();
            await stream.write(new Blob([contents], { type: mime }));
            await stream.close();
            return;
        }
    }
    window.blazorBuddyDownload(name, contents, mime);
}
