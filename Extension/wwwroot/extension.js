(() => {
    let connection;
    const maxBackups = 3;
    const maxBackupBytes = 32 * 1024 * 1024;

    function openLibrary() {
        connection ??= new Promise((resolve, reject) => {
            const request = indexedDB.open("blazorbuddy", 1);
            request.onupgradeneeded = () => request.result.createObjectStore("library");
            request.onsuccess = () => {
                const database = request.result;
                database.onversionchange = () => { database.close(); connection = undefined; };
                resolve(database);
            };
            request.onerror = () => { connection = undefined; reject(request.error); };
        });
        return connection;
    }

    async function libraryTransaction(mode, operation) {
        const database = await openLibrary();
        return new Promise((resolve, reject) => {
            const transaction = database.transaction("library", mode);
            const library = transaction.objectStore("library");
            const read = library.get("state");
            let result;
            read.onsuccess = () => {
                result = operation(library, read.result ?? { version: 0, nextId: 1, sessions: [] });
            };
            transaction.oncomplete = () => resolve(result);
            transaction.onabort = () => reject(transaction.error);
            transaction.onerror = () => reject(transaction.error);
        });
    }

    async function readBackups() {
        const database = await openLibrary();
        return new Promise((resolve, reject) => {
            const read = database.transaction("library").objectStore("library").get("automaticBackups");
            read.onsuccess = () => resolve(read.result ?? []);
            read.onerror = () => reject(read.error);
        });
    }

    function recordBackup(library, state, updated) {
        const request = library.get("automaticBackups");
        request.onsuccess = () => {
            const backups = request.result ?? [];
            const now = new Date().toISOString();
            function add({ version, sessions }) {
                if (!sessions.length) return;
                const data = JSON.stringify(sessions);
                if (data.length * 2 > maxBackupBytes || backups[0]?.data === data) return;
                backups.unshift({ version, created: now, count: sessions.length, data });
            }
            if (!backups.length) add(state);
            add(updated);
            if (backups[0]?.version !== updated.version && request.result?.length) return;
            let bytes = 0;
            const retained = backups.slice(0, maxBackups).filter(backup => {
                bytes += backup.data.length * 2;
                return bytes <= maxBackupBytes;
            });
            if (retained.length) library.put(retained, "automaticBackups");
        };
    }

    window.blazorBuddyLibrary = {
        read: () => libraryTransaction("readonly", (_, state) => state),
        write: (expected, updated) => libraryTransaction("readwrite", (library, state) => {
            if (state.version !== expected) return false;
            recordBackup(library, state, updated);
            library.put(updated, "state");
            return true;
        }),
        listBackups: async () => (await readBackups()).map(({ version, created, count }) => ({ version, created, count })),
        readBackup: async version => {
            const backup = (await readBackups()).find(item => item.version === version);
            return backup ? JSON.parse(backup.data) : null;
        }
    };

    let stopWatchingTabs;

    function watchTabs(receiver) {
        stopWatchingTabs?.();
        const windows = new Map();
        const dirtyWindows = new Set();
        const dirtyTabs = new Map();
        const queue = [];
        let dashboard;
        let stopped = false;
        let refreshing = false;
        let timer;

        function markTab(windowId, tab, changes) {
            const updated = { ...tab, ...changes };
            if (Object.keys(changes).every(key => tab[key] === updated[key])) return;
            const window = windows.get(windowId);
            window.tabs.set(tab.browserId, updated);
            dirtyTabs.set(tab.browserId, { windowId, tab: updated });
        }

        function setWindow(snapshot, previous) {
            let activeId;
            const tabs = new Map(snapshot.tabs.map(tab => {
                const cached = previous?.tabs.get(tab.browserId);
                const active = JSON.parse(tab.backupMetadata).active;
                if (active) activeId = tab.browserId;
                return [tab.browserId, cached && !active
                    ? { ...cached, isPinned: tab.isPinned, backupMetadata: tab.backupMetadata }
                    : tab];
            }));
            windows.set(snapshot.browserId, {
                ...snapshot,
                title: previous?.title ?? `Window ${windows.size + 1}`,
                tabs, activeId
            });
            dirtyWindows.add(snapshot.browserId);
        }

        async function syncWindow(windowId) {
            const [snapshot] = await window.blazorBuddyExtension.send({ kind: "captureWindow", windowId });
            if (snapshot) setWindow(snapshot, windows.get(windowId));
            else if (windows.delete(windowId)) dirtyWindows.add(windowId);
        }

        function updateTab(tab, active = tab.active) {
            const cached = windows.get(tab.windowId)?.tabs.get(tab.id);
            if (!cached) return;

            const changes = {
                isPinned: tab.pinned,
                backupMetadata: JSON.stringify({ active, groupId: tab.groupId })
            };
            if (active && (tab.pendingUrl || tab.url)) {
                changes.url = tab.pendingUrl || tab.url;
                changes.title = tab.title || tab.url;
            }
            markTab(tab.windowId, cached, changes);
        }

        async function activate({ tabId, windowId }) {
            const cached = windows.get(windowId);
            if (!cached) return;
            const previous = cached.tabs.get(cached.activeId);
            if (previous && cached.activeId !== tabId) {
                const metadata = JSON.parse(previous.backupMetadata);
                markTab(windowId, previous, { backupMetadata: JSON.stringify({ ...metadata, active: false }) });
            }
            cached.activeId = tabId;
            if (!cached.tabs.has(tabId)) return;
            const tab = await chrome.tabs.get(tabId).catch(() => null);
            if (tab?.active) updateTab(tab);
        }

        async function flush() {
            timer = undefined;
            refreshing = true;
            try {
                for (const operation of queue.splice(0)) {
                    if (stopped) return;
                    try {
                        await operation();
                    } catch (error) {
                        if (!stopped) console.error("Could not read BlazorBuddy browser changes.", error);
                    }
                }
                if (stopped || (!dirtyWindows.size && !dirtyTabs.size)) return;

                const upserts = [];
                const removed = [];
                for (const id of dirtyWindows) {
                    const snapshot = windows.get(id);
                    if (snapshot) {
                        const { activeId, ...details } = snapshot;
                        upserts.push({ ...details, tabs: [...snapshot.tabs.values()] });
                    }
                    else removed.push(id);
                }
                const tabs = [...dirtyTabs.values()].filter(change => !dirtyWindows.has(change.windowId));
                await receiver.invokeMethodAsync("ApplyOpenTabChanges", upserts, removed, tabs);
                dirtyWindows.clear();
                dirtyTabs.clear();
            } catch (error) {
                if (!stopped) console.error("Could not apply BlazorBuddy browser changes.", error);
            } finally {
                refreshing = false;
                if (queue.length && !stopped) schedule();
            }
        }

        function schedule() {
            if (!refreshing && timer === undefined) timer = setTimeout(flush, 75);
        }

        function enqueue(operation) {
            queue.push(operation);
            schedule();
        }

        const pendingWindows = new Set();
        function structureChanged(id) {
            if (pendingWindows.has(id)) return;
            pendingWindows.add(id);
            enqueue(() => {
                pendingWindows.delete(id);
                return syncWindow(id);
            });
        }

        const subscriptions = [
            [chrome.tabs.onUpdated, (_id, changes, tab) => {
                const cached = windows.get(tab.windowId)?.tabs.has(tab.id);
                if (cached && ("pinned" in changes || "groupId" in changes ||
                    (tab.active && ["url", "title", "status"].some(key => key in changes)))) {
                    enqueue(() => updateTab(tab));
                } else if (!cached && tab.id !== dashboard?.id && tab.incognito === dashboard?.incognito &&
                    (tab.pendingUrl || tab.url) && ("url" in changes || tab.active && "status" in changes)) {
                    structureChanged(tab.windowId);
                }
            }],
            [chrome.tabs.onCreated, tab => structureChanged(tab.windowId)],
            [chrome.tabs.onRemoved, (id, { windowId, isWindowClosing }) => enqueue(() => {
                const cached = windows.get(windowId);
                if (!cached) return;
                if (isWindowClosing) windows.delete(windowId);
                else if (!cached.tabs.delete(id)) return;
                else if (!cached.tabs.size) windows.delete(windowId);
                dirtyWindows.add(windowId);
            })],
            [chrome.tabs.onMoved, (_id, info) => structureChanged(info.windowId)],
            [chrome.tabs.onAttached, (_id, info) => structureChanged(info.newWindowId)],
            [chrome.tabs.onDetached, (_id, info) => structureChanged(info.oldWindowId)],
            [chrome.tabs.onReplaced, added => enqueue(async () => {
                const tab = await chrome.tabs.get(added).catch(() => null);
                if (tab) await syncWindow(tab.windowId);
            })],
            [chrome.tabs.onActivated, info => enqueue(() => activate(info))],
            [chrome.windows.onFocusChanged, id => enqueue(() => {
                for (const [windowId, snapshot] of windows) {
                    const metadata = JSON.parse(snapshot.backupMetadata);
                    if (metadata.focused === (windowId === id)) continue;
                    snapshot.backupMetadata = JSON.stringify({ ...metadata, focused: windowId === id });
                    dirtyWindows.add(windowId);
                }
            })],
            ...[chrome.tabGroups.onCreated, chrome.tabGroups.onUpdated, chrome.tabGroups.onRemoved]
                .map(event => [event, group => structureChanged(group.windowId)])
        ];
        for (const [event, listener] of subscriptions)
            event.addListener(listener);
        stopWatchingTabs = () => {
            stopped = true;
            clearTimeout(timer);
            for (const [event, listener] of subscriptions)
                event.removeListener(listener);
        };

        queue.push(async () => {
            dashboard = await chrome.tabs.getCurrent();
            const snapshots = await window.blazorBuddyExtension.send({ kind: "capture" });
            for (const snapshot of snapshots) setWindow(snapshot);
        });
        void flush();
    }
    window.blazorBuddyExtension = {
        watchTabs,
        unwatchTabs() {
            stopWatchingTabs?.();
            stopWatchingTabs = undefined;
        },
        async send(request) {
            const response = await chrome.runtime.sendMessage(request);
            if (response?.error) throw new Error(response.error);
            if (!response || !("value" in response)) throw new Error("The extension worker did not respond.");
            return response.value;
        }
    };
})();
