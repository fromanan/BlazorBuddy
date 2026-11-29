let pairing;
function getPairing() {
    pairing ??= (async () => {
        const { code } = await chrome.storage.local.get("code");
        if (code) return code;
        const fresh = Array.from(crypto.getRandomValues(new Uint8Array(24)),
            byte => byte.toString(16).padStart(2, "0")).join("");
        await chrome.storage.local.set({ code: fresh });
        return fresh;
    })().catch(error => {
        pairing = undefined;
        throw error;
    });
    return pairing;
}

function isLocal(url) {
    if (!url) return false;
    try {
        const parsed = new URL(url);
        return ["http:", "https:"].includes(parsed.protocol) &&
            ["localhost", "127.0.0.1"].includes(parsed.hostname);
    } catch {
        return false;
    }
}

function webUrl(value) {
    if (typeof value !== "string") return false;
    try {
        return ["http:", "https:"].includes(new URL(value).protocol);
    } catch {
        return false;
    }
}

async function capture(sender) {
    const windows = await chrome.windows.getAll({ populate: true, windowTypes: ["normal"] });
    return windows
        .filter(window => window.incognito === sender.tab.incognito)
        .map((window, index) => ({
            title: `Window ${index + 1}`,
            isIncognito: window.incognito,
            isCurrentWindow: window.id === sender.tab.windowId,
            tabs: (window.tabs ?? [])
                .filter(tab => tab.id !== sender.tab.id && tab.url)
                .map(tab => ({ title: tab.title || tab.url, url: tab.url, isPinned: tab.pinned }))
        }))
        .filter(window => window.tabs.length);
}

const historyAlarm = "blazorbuddy-history";
const defaultRetention = { maxSnapshots: 100, maxAgeDays: 30, intervalMinutes: 1 };
let recording = Promise.resolve();

function serialHistory(operation) {
    recording = recording.catch(() => {}).then(operation);
    return recording;
}

function validateRetention(settings) {
    const limits = { maxSnapshots: [1, 500], maxAgeDays: [1, 365], intervalMinutes: [1, 60] };
    return Object.fromEntries(Object.entries(limits).map(([key, [min, max]]) => {
        const value = settings?.[key];
        if (!Number.isInteger(value) || value < min || value > max)
            throw new Error("Enter history settings within the displayed ranges.");
        return [key, value];
    }));
}

function retainHistory(history, settings) {
    const cutoff = Date.now() - settings.maxAgeDays * 86400000;
    const retained = [];
    let bytes = 0;
    for (const entry of history) {
        if (Date.parse(entry.created) < cutoff) continue;
        bytes += new TextEncoder().encode(JSON.stringify(entry)).length;
        if (bytes > 16 * 1024 * 1024) break;
        retained.push(entry);
        if (retained.length === settings.maxSnapshots) break;
    }
    return retained;
}

async function readHistorySettings() {
    const { historySettings = defaultRetention } = await chrome.storage.local.get("historySettings");
    return historySettings;
}

async function setHistorySettings(requested) {
    const settings = validateRetention(requested);
    await serialHistory(async () => {
        const { history = [] } = await chrome.storage.local.get("history");
        await chrome.storage.local.set({ historySettings: settings, history: retainHistory(history, settings) });
        await chrome.alarms.create(historyAlarm, { periodInMinutes: settings.intervalMinutes });
    });
    return settings;
}

async function scheduleHistory() {
    const settings = await readHistorySettings();
    const alarm = await chrome.alarms.get(historyAlarm);
    if (alarm?.periodInMinutes !== settings.intervalMinutes)
        await chrome.alarms.create(historyAlarm, { periodInMinutes: settings.intervalMinutes });
    await recordHistory();
}

function recordHistory() {
    return serialHistory(async () => {
        const windows = (await capture({ tab: { incognito: false } }))
            .map(window => ({ ...window, tabs: window.tabs.filter(tab => webUrl(tab.url) && !isLocal(tab.url)) }))
            .filter(window => window.tabs.length);
        const { history = [], historySettings = defaultRetention } = await chrome.storage.local.get(["history", "historySettings"]);
        const prior = history[0];
        // Ignore title changes to avoid filling the timeline when a page updates its title.
        const shape = entries => JSON.stringify(entries.map(window => window.tabs.map(tab => [tab.url, tab.isPinned])));
        let newest = history;
        if (windows.length && (!prior || shape(prior.windows) !== shape(windows) ||
            Date.parse(prior.created) < Date.now() - historySettings.maxAgeDays * 86400000)) {
            const candidate = { sourceKey: crypto.randomUUID(), created: new Date().toISOString(), windows };
            if (retainHistory([candidate], historySettings).length) newest = [candidate, ...history];
        }
        const retained = retainHistory(newest, historySettings);
        if (retained.length !== history.length || retained[0]?.sourceKey !== prior?.sourceKey)
            await chrome.storage.local.set({ history: retained });
    });
}

function reportHistoryError(error) {
    console.warn("BlazorBuddy could not record a browser snapshot", error);
}

chrome.tabs.onUpdated.addListener((_id, change, tab) => {
    if (!tab.incognito && (change.url || typeof change.pinned === "boolean"))
        recordHistory().catch(reportHistoryError);
});
chrome.runtime.onStartup.addListener(() => scheduleHistory().catch(reportHistoryError));
chrome.runtime.onInstalled.addListener(() => scheduleHistory().catch(reportHistoryError));
chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === historyAlarm) recordHistory().catch(reportHistoryError);
});

async function restore(message, sender) {
    const { destination, windows } = message;
    if (!["original", "one", "current"].includes(destination) || !Array.isArray(windows) ||
        !windows.every(window => window && typeof window.isIncognito === "boolean" &&
            Array.isArray(window.tabs) && window.tabs.every(tab => tab && webUrl(tab.url) && typeof tab.isPinned === "boolean"))) {
        throw new Error("The restore request contains an invalid destination or link.");
    }
    const tabs = windows.flatMap(window => window.tabs);
    if (!tabs.length || tabs.length > 5000)
        throw new Error("Restore between 1 and 5,000 web links at a time.");

    const privateWindows = windows.some(window => window.isIncognito);
    if (destination !== "original" && windows.some(window => window.isIncognito !== privateWindows))
        throw new Error("Restore mixed private and regular tabs to their original windows.");
    if (destination === "current" && privateWindows !== sender.tab.incognito)
        throw new Error("The current window's privacy mode does not match this collection.");
    if (privateWindows && !await chrome.extension.isAllowedIncognitoAccess())
        throw new Error("Enable incognito access for the companion to restore private windows.");

    let opened = 0;
    try {
        if (destination === "current") {
            for (const tab of tabs) {
                await chrome.tabs.create({ url: tab.url, windowId: sender.tab.windowId, active: false, pinned: tab.isPinned });
                opened++;
            }
        } else {
            const targets = destination === "one" ? [{ tabs, isIncognito: privateWindows }] : windows;
            for (const target of targets) {
                if (!target.tabs.length) continue;
                const created = await chrome.windows.create({
                    url: target.tabs.map(tab => tab.url), incognito: target.isIncognito
                });
                opened += target.tabs.length;
                if (target.tabs.some(tab => tab.isPinned)) {
                    const openedTabs = (await chrome.tabs.query({ windowId: created.id }))
                        .sort((first, second) => first.index - second.index);
                    for (const [index, tab] of target.tabs.entries()) {
                        if (tab.isPinned && openedTabs[index])
                            await chrome.tabs.update(openedTabs[index].id, { pinned: true });
                    }
                }
            }
        }
    } catch {
        throw new Error(`The browser stopped the restore after opening ${opened} of ${tabs.length} links.`);
    }

    return opened;
}

async function dispatchBrowserCommand(message, sender) {
    switch (message.kind) {
        case "capture": return capture(sender);
        case "history": {
            if (sender.tab.incognito) return { snapshots: [], privateProfile: true };
            const { history = [], historySettings = defaultRetention } = await chrome.storage.local.get(["history", "historySettings"]);
            return { snapshots: retainHistory(history, historySettings), ...historySettings };
        }
        case "restore": return restore(message, sender);
        default: throw new Error("The companion command is unsupported.");
    }
}

const standalone = !chrome.runtime.onMessageExternal || !chrome.runtime.getManifest().externally_connectable;
if (standalone) {
    chrome.action.onClicked.addListener(async () => {
        const url = chrome.runtime.getURL("index.html");
        const [existing] = await chrome.tabs.query({ url });
        if (existing?.id !== undefined) {
            await chrome.windows.update(existing.windowId, { focused: true });
            await chrome.tabs.update(existing.id, { active: true });
        } else
            await chrome.tabs.create({ url });
    });
}

chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (standalone && sender.id === chrome.runtime.id && sender.frameId === 0 && sender.tab &&
        sender.url === chrome.runtime.getURL("index.html")) {
        dispatchBrowserCommand(message, sender).then(value => reply({ value }), error => reply({ error: error.message }));
        return true;
    }
    if (sender.url !== chrome.runtime.getURL("pair.html")) return;
    const operation = message?.kind === "pair"
        ? Promise.all([standalone ? Promise.resolve(null) : getPairing(), readHistorySettings()]).then(([code, settings]) => ({ code, settings }))
        : message?.kind === "history-settings" ? setHistorySettings(message.settings).then(settings => ({ settings })) : null;
    if (!operation) return;
    operation.then(reply, error => reply({ error: error.message }));
    return true;
});

if (!standalone) chrome.runtime.onMessageExternal.addListener((message, sender, reply) => {
    if (!sender.tab || sender.frameId !== 0 || !isLocal(sender.url) || !isLocal(sender.tab.url)) return;
    (async () => {
        if (typeof message?.code !== "string" || message.code !== await getPairing())
            throw new Error("The companion pairing code does not match.");
        return dispatchBrowserCommand(message, sender);
    })().then(value => reply({ value }), error => reply({ error: error.message }));
    return true;
});
