# BlazorBuddy

BlazorBuddy runs either as a standalone Chromium extension or as a Blazor Server app with a Chromium companion.

## Build and install the standalone extension

Use a .NET 10 or newer SDK and PowerShell 7. From the repository root, run:

```powershell
./Tools/Publish-Extension.ps1
```

Open the browser's extensions page, enable developer mode, and **Load unpacked** from `Extension/bin/published`. After each successful publish, use **Reload** on that extension's card and reopen its app tab. Keep loading from the same path and profile to retain the same extension identity and local library. To move from an earlier unpacked path, back up the old instance and restore into the new one before removing the old instance.

The publisher stages and verifies a complete package before replacing the live folder. Generated files stay out of Git, and the last successful package is kept in `Extension/bin/published-previous`. For a separate, one-off package, run `Tools/Build-Extension.ps1` with explicit artifact and fresh output directories.

Use the toolbar action to open BlazorBuddy, then select **Refresh browser tabs**. The app runs fully inside the extension and stores the library in IndexedDB and automatic recovery snapshots in Chromium extension storage. Open the extension's options to configure snapshot history.

In **Current Session**, use **Focus** or **Close** on a captured tab. **Save and close window tabs** saves the captured window as a collection before closing its captured tabs. If a tab changes after capture, refresh before closing it. With **Original windows**, the extension restores saved bounds, window state, pins, active tabs, and tab groups where Chrome supports them. Use **Deleted collections** to recover saved collections you deleted. The trash is stored in the library and survives a browser restart.

Move an existing library to the extension using **Back up** and **Restore backup**. The server app keeps its SQLite library and applies its database migrations at startup.

The standalone extension keeps up to three automatic library backups in the current browser profile, with a combined
32 MiB storage limit. Open **Restore backup → Automatic backups** to restore missing collections, history, and deleted
collections from a retained version. Restore keeps existing entries. Use a downloaded backup when moving to another
profile or recovering after the browser profile's extension data has been removed.

The Blazor Server host also targets .NET 10 and uses the shared MudBlazor UI.

## Transfer a Session Buddy library

Select **Import** in the toolbar to select a file or paste text. BlazorBuddy accepts Session Buddy 4.1.2 collection JSON and backup records, legacy session JSON, Session Buddy collection CSV, and text containing HTTP or HTTPS links. Imports add entries to the existing library. Repeated imports can add duplicates.

**Export** downloads collection JSON with titles, folders, links and pinned state. **Back up** downloads a Session Buddy-compatible backup containing collections and history. Use **Restore backup** to add entries from that file, a Session Buddy backup, or an older BlazorBuddy backup. Repeating a restore skips entries already restored from that backup. BlazorBuddy also backs up deleted collections. After restoring a BlazorBuddy backup, open
**Deleted collections** to recover them.

## Connect Chromium to the Blazor Server app

Use Chrome or a Chromium browser that supports Manifest V3 and extension messaging.

1. Open the browser's extensions page, enable developer mode, and choose **Load unpacked**. Select the repository's [BrowserCompanion](BrowserCompanion) folder.
2. Open the **BlazorBuddy Browser Companion** toolbar popup. Set the displayed environment variables for the local BlazorBuddy process before starting it. In PowerShell, use `$env:BrowserCompanion__ExtensionId = '<extension id>'` and `$env:BrowserCompanion__PairingCode = '<pairing code>'`. Keep the pairing code private.
3. Open BlazorBuddy on localhost or 127.0.0.1 in the same browser profile. Select **Refresh browser tabs** to capture the current windows, then **Save** to create a collection.
4. Select a saved collection and use **Open** to restore its HTTP and HTTPS links into separate windows, one new window, or the current window. Restoring private windows requires the browser's **Allow in incognito** permission for the companion.

The companion popup lets you configure the maximum snapshot count, maximum age in days, and periodic capture interval. It defaults to 100 snapshots, 30 days, and a one-minute interval. A 16 MiB limit also applies. It records on browser startup, URL or pin changes, and the configured alarm. Refreshing the library applies age and count limits to synced automatic snapshots. After a crash or restart, refresh browser tabs to sync the retained snapshots. Open **Previous Sessions** and choose a snapshot to restore. Incognito and loopback tabs are excluded from automatic snapshots.

Saved collections can be pinned, color-coded, and deduplicated. Use the folder and link move buttons to change manual order. Clear any search and choose **Manual order** to bring back the link move buttons after sorting. The toolbar export picker offers JSON, CSV, HTML, Markdown, URL lists, title/URL pairs, and grouped text.
