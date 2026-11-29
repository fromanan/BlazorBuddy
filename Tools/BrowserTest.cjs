const { execFile, spawn } = require("node:child_process");
const { mkdtemp, readFile } = require("node:fs/promises");
const path = require("node:path");
const { setTimeout: delay } = require("node:timers/promises");
const { promisify } = require("node:util");

async function waitForClose(closed) {
    const timeout = new AbortController();
    try {
        return await Promise.race([closed.then(() => true), delay(5000, false, { signal: timeout.signal })]);
    } finally {
        timeout.abort();
    }
}

async function requestClose(portFile) {
    const [port, endpoint] = (await readFile(portFile, "utf8")).split(/\r?\n/);
    const socket = new WebSocket(`ws://127.0.0.1:${port}${endpoint}`);
    try {
        await new Promise((resolve, reject) => {
            const timeout = AbortSignal.timeout(2000);
            timeout.addEventListener("abort", () => reject(timeout.reason), { once: true });
            socket.addEventListener("error", reject, { once: true });
            socket.addEventListener("open", () => {
                socket.send(JSON.stringify({ id: 1, method: "Browser.close" }));
            }, { once: true });
            socket.addEventListener("message", ({ data }) => {
                const response = JSON.parse(data);
                if (response.id === 1 && !response.error) resolve();
            });
            // Chromium can tear down the connection before sending the reply.
            socket.addEventListener("close", resolve, { once: true });
        });
    } finally {
        socket.close();
    }
}

async function closeBrowser(child, closed, portFile, abrupt = false) {
    const isRunning = () => child.pid && child.exitCode === null && child.signalCode === null;
    if (!abrupt && isRunning()) {
        try {
            await requestClose(portFile);
            if (await waitForClose(closed)) return;
        } catch {
            // Startup may have failed before Chromium wrote its DevTools endpoint.
        }
    }
    if (isRunning()) {
        try {
            if (process.platform === "win32") {
                await promisify(execFile)("taskkill.exe", ["/PID", String(child.pid), "/T", "/F"], {
                    windowsHide: true,
                    timeout: 5000,
                });
            } else {
                child.kill("SIGKILL");
            }
        } catch (error) {
            if (isRunning()) throw error;
        }
    }
    if (!await waitForClose(closed)) throw new Error(`Browser PID ${child.pid} did not close`);
}

// Keep startup checks and test assertions inside run so either can fail safely.
async function withBrowser(options, run) {
    const profile = await mkdtemp(path.join(path.resolve(options.artifactRoot), "browser-profile-"));
    return runBrowser(options, profile, run);
}

async function runBrowser({ executable, args = [], onStderr }, profile, run) {
    const portFile = path.join(profile, "DevToolsActivePort");
    const child = spawn(executable, [
        `--user-data-dir=${profile}`, "--remote-debugging-port=0", ...args,
    ], { windowsHide: true, stdio: ["ignore", "ignore", onStderr ? "pipe" : "ignore"] });
    child.stderr?.on("data", onStderr);
    const closed = new Promise(resolve => child.once("close", resolve));
    const started = new Promise((resolve, reject) => {
        child.once("spawn", resolve);
        child.on("error", reject);
    });
    try {
        await started;
        let restarted = false;
        const restartAfterCrash = async next => {
            if (restarted) throw new Error("This browser run already restarted");
            restarted = true;
            await closeBrowser(child, closed, portFile, true);
            return runBrowser({ executable, args, onStderr }, profile, next);
        };
        return await run({ profile, portFile, restartAfterCrash });
    } finally {
        await closeBrowser(child, closed, portFile);
    }
}

module.exports = { withBrowser };
