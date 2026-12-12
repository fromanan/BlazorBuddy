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

const topicStopWords = new Set("about all and are best can com docs for from guide has home how into more new not official search that the their this use using was what when where which will with works www you your youtube".split(" "));

function suggestWindowTitle(tabs) {
    const topics = new Map();
    for (const tab of tabs) {
        const words = tab.title?.normalize("NFKC").match(/[\p{L}\p{N}]+/gu) ?? [];
        const seen = new Set();
        for (const word of words) {
            const key = word.toLowerCase();
            if (word.length < 3 || !/\p{L}/u.test(word) || topicStopWords.has(key) || seen.has(key)) continue;
            seen.add(key);
            const topic = topics.get(key) ?? { word, count: 0 };
            topic.count++;
            topics.set(key, topic);
        }
    }
    return [...topics.values()]
        .filter(topic => topic.count >= Math.max(2, Math.ceil(tabs.length / 3)))
        .sort((first, second) => second.count - first.count || first.word.localeCompare(second.word))
        .slice(0, 2).map(topic => topic.word[0].toUpperCase() + topic.word.slice(1)).join(" · ") || "Window";
}

async function bookmarkedUrls() {
    const urls = new Set();
    const stack = await chrome.bookmarks?.getTree().catch(() => []) ?? [];
    while (stack.length) {
        const node = stack.pop();
        if (node.url) urls.add(node.url);
        for (const child of node.children ?? []) stack.push(child);
    }
    return urls;
}

const defaultBrowserSettings = {
    ignorePinned: false, ignoreNewTabs: false, ignoreBrowserPages: false,
    showTabCount: false, confirmClose: true, confirmLargeRestore: true
};

async function readBrowserSettings() {
    const { browserSettings } = await chrome.storage.local.get("browserSettings");
    return { ...defaultBrowserSettings, ...browserSettings };
}

function ignoredTab(tab, url, settings) {
    if (settings.ignorePinned && tab.pinned) return true;
    const newTab = /^(about:blank|(?:chrome|edge):\/\/(?:newtab|new-tab-page)\/?)(?:[?#].*)?$/.test(url);
    if (settings.ignoreNewTabs && newTab) return true;
    return settings.ignoreBrowserPages && /^(about|chrome|edge|devtools):/.test(url);
}

async function capture(sender, windowId, includeUrl) {
    const options = { populate: true, windowTypes: ["normal"] };
    const windows = windowId === undefined
        ? await chrome.windows.getAll(options)
        : [await chrome.windows.get(windowId, { populate: true }).catch(() => null)].filter(window => window?.type === "normal");
    if (!windows.length) return [];
    const [groups, bookmarks, settings] = await Promise.all([
        chrome.tabGroups?.query(windowId === undefined ? {} : { windowId }) ?? [],
        includeUrl || sender.tab.incognito ? new Set() : bookmarkedUrls(),
        readBrowserSettings()
    ]);
    return windows
        .filter(window => window.incognito === sender.tab.incognito)
        .map(window => {
            const tabs = (window.tabs ?? []).filter(tab => {
                const url = tab.pendingUrl || tab.url;
                return tab.id !== sender.tab.id && url && (!includeUrl || includeUrl(url)) && !ignoredTab(tab, url, settings);
            });
            const browserTitle = typeof window.title === "string" ? window.title.trim() : "";
            return {
                title: browserTitle || suggestWindowTitle(tabs),
                browserId: window.id,
                backupMetadata: JSON.stringify({
                    left: window.left, top: window.top, width: window.width, height: window.height,
                    state: window.state, focused: window.focused, browserTitle,
                    tabGroups: groups.filter(group => group.windowId === window.id)
                        .map(({ id, title, color, collapsed }) => ({ id, title, color, collapsed }))
                }),
                isIncognito: window.incognito,
                isCurrentWindow: window.id === sender.tab.windowId,
                tabs: tabs.map(tab => ({
                    browserId: tab.id, title: tab.title || tab.url, url: tab.pendingUrl || tab.url, isPinned: tab.pinned,
                    isBookmarked: bookmarks.has(tab.pendingUrl || tab.url),
                    backupMetadata: JSON.stringify({ active: tab.active, groupId: tab.groupId })
                }))
            };
        })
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
        const windows = (await capture({ tab: { incognito: false } }, undefined, url => webUrl(url) && !isLocal(url)))
            .map(({ browserId, ...window }) => ({
                ...window,
                tabs: window.tabs.map(({ browserId, ...tab }) => tab)
            }));
        const { history = [], historySettings = defaultRetention } = await chrome.storage.local.get(["history", "historySettings"]);
        const prior = history[0];
        // Ignore title changes to avoid filling the timeline when a page updates its title.
        const shape = entries => JSON.stringify(entries.map(window => [
            JSON.parse(window.backupMetadata ?? "{}")?.tabGroups ?? [],
            window.tabs.map(tab => [tab.url, tab.isPinned, tab.backupMetadata])
        ]));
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

async function control(message, sender) {
    const { action, windowId, tabs } = message;
    if (!["focus", "close"].includes(action) || !Number.isInteger(windowId) ||
        !Array.isArray(tabs) || !tabs.length || tabs.some(tab => !Number.isInteger(tab?.id) || tab.id === sender.tab.id))
        throw new Error("Refresh the current browser session before controlling its tabs.");

    async function validateCurrentTabs() {
        const window = await chrome.windows.get(windowId, { populate: true });
        if (window.incognito !== sender.tab.incognito)
            throw new Error("The window's privacy mode does not match.");
        if (tabs.some(expected => !window.tabs.some(tab => tab.id === expected.id &&
            (tab.pendingUrl || tab.url) === expected.url)))
            throw new Error("The selected tabs changed. Refresh browser tabs and try again.");
    }

    await validateCurrentTabs();

    if (action === "focus") {
        await chrome.tabs.update(tabs[0].id, { active: true });
        await chrome.windows.update(windowId, { focused: true });
    } else {
        if (!sender.tab.incognito) await recordHistory();
        await validateCurrentTabs();
        await chrome.tabs.remove([...new Set(tabs.map(tab => tab.id))]);
    }
    return true;
}

function windowBounds(metadata) {
    const bounds = {};
    for (const key of ["left", "top", "width", "height"]) {
        const value = metadata?.[key];
        if (Number.isInteger(value) && Math.abs(value) < 100000 &&
            (!["width", "height"].includes(key) || value > 0))
            bounds[key] = value;
    }
    return bounds;
}

async function recreateGroups(windowId, target, openedTabs) {
    if (!chrome.tabGroups || target.isIncognito) return;
    const groups = new Map();
    target.tabs.forEach((tab, index) => {
        const id = tab.metadata?.groupId;
        if (Number.isInteger(id) && id >= 0 && openedTabs[index] && !tab.isPinned) {
            if (!groups.has(id)) groups.set(id, []);
            groups.get(id).push(openedTabs[index].id);
        }
    });
    for (const [id, tabIds] of groups) {
        const groupId = await chrome.tabs.group({ tabIds, createProperties: { windowId } });
        const saved = Array.isArray(target.metadata?.tabGroups)
            ? target.metadata.tabGroups.find(group => group?.id === id) : null;
        if (!saved) continue;
        const settings = {};
        if (typeof saved.title === "string") settings.title = saved.title;
        if (["grey", "blue", "red", "yellow", "green", "pink", "purple", "cyan", "orange"].includes(saved.color))
            settings.color = saved.color;
        if (typeof saved.collapsed === "boolean") settings.collapsed = saved.collapsed;
        if (Object.keys(settings).length) await chrome.tabGroups.update(groupId, settings);
    }
}

function fileUrl(value) {
    try { return new URL(value).protocol === "file:"; }
    catch { return false; }
}

async function restore(message, sender) {
    const { destination } = message;
    let { windows } = message;
    if (!["original", "one", "current"].includes(destination) || !Array.isArray(windows) ||
        !windows.every(window => window && typeof window.isIncognito === "boolean" &&
            Array.isArray(window.tabs) && window.tabs.every(tab => tab &&
                (webUrl(tab.url) || fileUrl(tab.url)) && typeof tab.isPinned === "boolean"))) {
        throw new Error("The restore request contains an invalid destination or link.");
    }
    const requested = windows.reduce((count, window) => count + window.tabs.length, 0);
    if (!requested || requested > 5000)
        throw new Error("Restore between 1 and 5,000 links at a time.");
    if (windows.some(window => window.tabs.some(tab => fileUrl(tab.url))) &&
        !await chrome.extension.isAllowedFileSchemeAccess()) {
        windows = windows.map(window => ({ ...window, tabs: window.tabs.filter(tab => !fileUrl(tab.url)) }));
    }
    windows = windows.filter(window => window.tabs.length > 0);
    const tabs = windows.flatMap(window => window.tabs);
    if (!tabs.length) throw new Error("Enable file URL access in extension settings to open these local files.");

    const privateWindows = windows.some(window => window.isIncognito);
    if (destination !== "original" && windows.some(window => window.isIncognito !== privateWindows))
        throw new Error("Restore mixed private and regular tabs to their original windows.");
    if (destination === "current" && privateWindows !== sender.tab.incognito)
        throw new Error("The current window's privacy mode does not match this collection.");
    if (privateWindows && !await chrome.extension.isAllowedIncognitoAccess())
        throw new Error("Enable incognito access for the companion to restore private windows.");

    let opened = 0;
    const batch = requested > 25;
    async function addTab(tab, windowId) {
        if (batch && opened > 0 && opened % 8 === 0)
            await new Promise(resolve => setTimeout(resolve, 50));
        const created = await chrome.tabs.create({ url: tab.url, windowId, active: false });
        opened++;
        return created;
    }
    try {
        if (destination === "current") {
            for (const target of windows) {
                const openedTabs = [];
                for (const tab of target.tabs) {
                    const created = await addTab(tab, sender.tab.windowId);
                    openedTabs.push(created);
                    if (tab.isPinned) await chrome.tabs.update(created.id, { pinned: true });
                }
                await recreateGroups(sender.tab.windowId, target, openedTabs);
            }
        } else {
            const targets = destination === "one" ? [{ tabs, isIncognito: privateWindows }] : windows;
            let focusedWindowId;
            for (const target of targets) {
                if (!target.tabs.length) continue;
                const created = await chrome.windows.create({
                    url: batch ? target.tabs[0].url : target.tabs.map(tab => tab.url), incognito: target.isIncognito,
                    ...(destination === "original" ? windowBounds(target.metadata) : {})
                });
                opened += batch ? 1 : target.tabs.length;
                if (batch) {
                    for (const tab of target.tabs.slice(1)) await addTab(tab, created.id);
                }
                const openedTabs = (await chrome.tabs.query({ windowId: created.id }))
                    .sort((first, second) => first.index - second.index);
                if (target.tabs.some(tab => tab.isPinned)) {
                    for (const [index, tab] of target.tabs.entries()) {
                        if (tab.isPinned && openedTabs[index])
                            await chrome.tabs.update(openedTabs[index].id, { pinned: true });
                    }
                }
                if (destination === "original") {
                    await recreateGroups(created.id, target, openedTabs);
                    const active = target.tabs.findIndex(tab => tab.metadata?.active === true);
                    if (active >= 0 && openedTabs[active])
                        await chrome.tabs.update(openedTabs[active].id, { active: true });
                    const state = target.metadata?.state;
                    if (["maximized", "minimized", "fullscreen"].includes(state))
                        await chrome.windows.update(created.id, { state });
                    if (target.metadata?.focused && state !== "minimized") focusedWindowId = created.id;
                } else {
                    let offset = 0;
                    for (const source of windows) {
                        await recreateGroups(created.id, source, openedTabs.slice(offset, offset + source.tabs.length));
                        offset += source.tabs.length;
                    }
                }
            }
            if (focusedWindowId !== undefined) await chrome.windows.update(focusedWindowId, { focused: true });
        }
    } catch {
        throw new Error(`The browser stopped the restore after opening ${opened} of ${tabs.length} links.`);
    }

    return opened;
}

async function dispatchBrowserCommand(message, sender) {
    switch (message.kind) {
        case "capture": return capture(sender);
        case "captureWindow":
            if (!standalone || !Number.isInteger(message.windowId)) throw new Error("Invalid window capture.");
            return capture(sender, message.windowId);
        case "history": {
            if (sender.tab.incognito) return { snapshots: [], privateProfile: true };
            const { history = [], historySettings = defaultRetention } = await chrome.storage.local.get(["history", "historySettings"]);
            return { snapshots: retainHistory(history, historySettings), ...historySettings };
        }
        case "restore": return restore(message, sender);
        case "control":
            if (!standalone) throw new Error("Live tab controls require the standalone extension.");
            return control(message, sender);
        default: throw new Error("The companion command is unsupported.");
    }
}

const standalone = !chrome.runtime.onMessageExternal || !chrome.runtime.getManifest().externally_connectable;
if (standalone) {
    let badgeTimer;
    const scheduleBadge = () => {
        clearTimeout(badgeTimer);
        badgeTimer = setTimeout(async () => {
            try {
                const settings = await readBrowserSettings();
                const tabs = settings.showTabCount ? await chrome.tabs.query({ windowType: "normal" }) : [];
                const ownPages = chrome.runtime.getURL("");
                const count = tabs.filter(tab => {
                    const url = tab.pendingUrl || tab.url;
                    return !tab.incognito && url && !url.startsWith(ownPages) && !ignoredTab(tab, url, settings);
                }).length;
                await chrome.action.setBadgeText({ text: count ? String(count) : "" });
            } catch (error) {
                console.warn("BlazorBuddy could not update its tab count", error);
            }
        }, 200);
    };
    chrome.runtime.onInstalled.addListener(scheduleBadge);
    chrome.runtime.onStartup.addListener(scheduleBadge);
    chrome.tabs.onCreated.addListener(scheduleBadge);
    chrome.tabs.onRemoved.addListener(scheduleBadge);
    chrome.tabs.onUpdated.addListener((_id, changes) => {
        if ("url" in changes || "pinned" in changes) scheduleBadge();
    });
    chrome.storage.onChanged.addListener((changes, area) => {
        if (area === "local" && changes.browserSettings) scheduleBadge();
    });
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
        sender.url?.split(/[?#]/, 1)[0] === chrome.runtime.getURL("index.html")) {
        dispatchBrowserCommand(message, sender).then(value => reply({ value }), error => reply({ error: error.message }));
        return true;
    }
    if (sender.url !== chrome.runtime.getURL("pair.html")) return;
    const operation = message?.kind === "pair"
        ? Promise.all([standalone ? null : getPairing(), readHistorySettings(), standalone ? readBrowserSettings() : null])
            .then(([code, settings, browserSettings]) => ({ code, settings, browserSettings }))
        : message?.kind === "history-settings" ? setHistorySettings(message.settings).then(settings => ({ settings }))
        : standalone && message?.kind === "browser-settings" ? saveBrowserSettings(message.settings) : null;
    if (!operation) return;
    operation.then(reply, error => reply({ error: error.message }));
    return true;
});

async function saveBrowserSettings(input) {
    const settings = {};
    for (const key of Object.keys(defaultBrowserSettings)) {
        if (typeof input?.[key] !== "boolean") throw new Error("Invalid browser settings.");
        settings[key] = input[key];
    }
    await chrome.storage.local.set({ browserSettings: settings });
    await recordHistory();
    return { browserSettings: settings };
}

if (!standalone) chrome.runtime.onMessageExternal.addListener((message, sender, reply) => {
    if (!sender.tab || sender.frameId !== 0 || !isLocal(sender.url) || !isLocal(sender.tab.url)) return;
    (async () => {
        if (typeof message?.code !== "string" || message.code !== await getPairing())
            throw new Error("The companion pairing code does not match.");
        return dispatchBrowserCommand(message, sender);
    })().then(value => reply({ value }), error => reply({ error: error.message }));
    return true;
});
