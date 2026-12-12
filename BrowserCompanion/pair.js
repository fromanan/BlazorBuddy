const form = document.querySelector("#history-settings");
const status = document.querySelector("#history-status");
const save = form.querySelector("button");
const browserForm = document.querySelector("#browser-settings");
const browserStatus = document.querySelector("#browser-status");
const saveBrowserSettings = browserForm.querySelector("button");

async function send(request) {
    const result = await chrome.runtime.sendMessage(request);
    if (result?.error) throw new Error(result.error);
    if (!result) throw new Error("The browser companion did not respond.");
    return result;
}

send({ kind: "pair" }).then(({ code, settings, browserSettings }) => {
    if (code) {
        document.querySelector("#pairing").hidden = false;
        document.querySelector("#connection").value =
        `BrowserCompanion__ExtensionId=${chrome.runtime.id}\nBrowserCompanion__PairingCode=${code}`;
    }
    for (const [name, value] of Object.entries(settings))
        form.elements.namedItem(name).value = value;
    save.disabled = false;
    if (browserSettings) {
        for (const [name, value] of Object.entries(browserSettings))
            browserForm.elements.namedItem(name).checked = value;
        browserForm.hidden = false;
        saveBrowserSettings.disabled = false;
    }
    status.textContent = "";
}).catch(error => { status.textContent = error.message; });

form.addEventListener("submit", async event => {
    event.preventDefault();
    save.disabled = true;
    status.textContent = "Saving history settings…";
    try {
        const settings = Object.fromEntries(Array.from(new FormData(form), ([name, value]) => [name, Number(value)]));
        await send({ kind: "history-settings", settings });
        status.textContent = "History settings saved.";
    } catch (error) {
        status.textContent = error.message;
    } finally {
        save.disabled = false;
    }
});

browserForm.addEventListener("submit", async event => {
    event.preventDefault();
    saveBrowserSettings.disabled = true;
    browserStatus.textContent = "Saving browser settings…";
    try {
        const settings = Object.fromEntries([...browserForm.elements]
            .filter(input => input.type === "checkbox").map(input => [input.name, input.checked]));
        await send({ kind: "browser-settings", settings });
        browserStatus.textContent = "Browser settings saved.";
    } catch (error) {
        browserStatus.textContent = error.message;
    } finally {
        saveBrowserSettings.disabled = false;
    }
});
