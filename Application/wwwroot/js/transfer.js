window.blazorBuddyDownload = (name, contents, mime = "application/json") => {
    const url = URL.createObjectURL(new Blob([contents], { type: mime }));
    const link = document.createElement("a");
    link.href = url;
    link.download = name;
    document.body.append(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
};

window.blazorBuddyReadText = (field) => new Blob([field.value]);
window.blazorBuddyClearText = (field) => { field.value = ""; };
window.blazorBuddyFocusResult = (folderIndex, linkIndex) => {
    const folder = document.querySelectorAll(".window-list > .window")[folderIndex];
    const target = folderIndex < 0 ? document.getElementById("selected-workspace") :
        linkIndex < 0 ? folder : folder?.querySelectorAll(".tab-list > .tab")[linkIndex];
    if (!target) return;
    target.tabIndex = -1;
    target.focus({ preventScroll: true });
    target.scrollIntoView({ block: "center" });
};
window.blazorBuddyBrowser = (id, request) => new Promise((resolve, reject) => {
    const runtime = window.chrome?.runtime;
    if (!runtime?.sendMessage) {
        reject(new Error("The Chromium companion is unavailable in this browser."));
        return;
    }
    runtime.sendMessage(id, request, response => {
        if (runtime.lastError || !response) {
            reject(new Error("Could not reach the Chromium companion. Check that it is installed and enabled."));
        } else if (response.error) {
            reject(new Error(response.error));
        } else {
            resolve(["capture", "history"].includes(request.kind) ? new Blob([JSON.stringify(response.value)]) : response.value);
        }
    });
});
