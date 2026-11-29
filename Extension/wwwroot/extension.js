(() => {
    let connection;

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

    window.blazorBuddyLibrary = {
        read: () => libraryTransaction("readonly", (_, state) => state),
        write: (expected, updated) => libraryTransaction("readwrite", (library, state) => {
            if (state.version !== expected) return false;
            library.put(updated, "state");
            return true;
        })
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
