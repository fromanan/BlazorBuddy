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

    window.blazorBuddyExtension = {
        async send(request) {
            const response = await chrome.runtime.sendMessage(request);
            if (response?.error) throw new Error(response.error);
            if (!response || !("value" in response)) throw new Error("The extension worker did not respond.");
            return response.value;
        }
    };
})();
