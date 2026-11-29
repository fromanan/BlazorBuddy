using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Application.Data;
using Application.Data.Models;

namespace Application.Services;

internal static class SessionBuddyBackup
{
    public const string DeletedCollectionsProperty = "blazorBuddyDeletedCollections";

    public static bool IsBackup(JsonElement value) => value.ValueKind == JsonValueKind.Object &&
        ((value.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String &&
          format.GetString() is "nxs.json.v1" or "nxs.json.v2") ||
         value.TryGetProperty("blazorBuddyBackup", out _) ||
         (value.TryGetProperty("sessions", out var sessions) && sessions.ValueKind == JsonValueKind.Array));

    public static object Create(List<Session> sessions)
    {
        var historyIds = new HashSet<long>();
        var collectionIds = new HashSet<string>(StringComparer.Ordinal);
        return new
        {
            format = "nxs.json.v2",
            backupId = Guid.NewGuid().ToString("N"),
            created = DateTimeOffset.UtcNow,
            source = new { type = "client", id = "BlazorBuddy", version = "1", language = CultureInfo.CurrentUICulture.Name, ua = "BlazorBuddy" },
            collections = sessions.Where(session => session.SessionType is SessionType.Saved or SessionType.Updated)
                .Select(session => WriteCollection(session, collectionIds)).ToArray(),
            history = sessions.Where(session => session.SessionType == SessionType.Previous)
                .Select(session => WriteHistory(session, historyIds)).ToArray(),
            blazorBuddyDeletedCollections = sessions.Where(session => session.SessionType == SessionType.DeletedCollection)
                .Select(session => WriteCollection(session, collectionIds)).ToArray()
        };
    }

    private static JsonObject WriteCollection(Session session, HashSet<string> ids)
    {
        var value = Metadata(session.BackupMetadata);
        var id = value["id"] is JsonValue native && native.TryGetValue<string>(out var nativeId) && nativeId.Length is > 0 and <= 40
            ? nativeId : session.BackupId;
        if (!ids.Add(id))
        {
            id = session.BackupId;
            ids.Add(id);
        }

        var created = Epoch(session.Created ?? session.LastChange);
        var updated = Math.Max(created, Epoch(session.LastChange));
        var wasPinned = value["pinned"] is JsonValue pin && pin.TryGetValue<long>(out var timestamp) && timestamp > 0;
        value["id"] = id;
        value["created"] = created;
        value["updated"] = updated;
        value["touched"] ??= updated;
        value["title"] = session.Title;
        value["color"] = session.Color;
        if (!session.IsPinned || !wasPinned)
            value["pinned"] = session.IsPinned ? updated : 0;
        value["folders"] = new JsonArray(session.Windows.Select(folder => WriteWindow(folder, false)).ToArray());
        return value;
    }

    private static JsonObject WriteHistory(Session session, HashSet<long> ids)
    {
        var value = Metadata(session.BackupMetadata);
        var instant = value["instant"] is JsonValue native && native.TryGetValue<long>(out var original)
            ? original : Epoch(session.LastChange);
        var id = value["id"] is JsonValue nativeId && nativeId.TryGetValue<long>(out var originalId) ? originalId : instant;
        while (!ids.Add(id)) id++;
        value["id"] = id;
        value["instant"] = instant;
        value["created"] = Epoch(session.Created ?? session.LastChange);
        value["type"] ??= "snapshot-scheduled";
        value["windows"] = new JsonArray(session.Windows.Select(window => WriteWindow(window, true)).ToArray());
        if (!string.IsNullOrEmpty(session.Title)) value["title"] = session.Title;
        return value;
    }

    private static JsonObject WriteWindow(Window window, bool history)
    {
        var value = Metadata(window.BackupMetadata);
        if (history)
            value["id"] ??= window.Id;
        else if (value["id"] is not JsonValue id || !id.TryGetValue<string>(out _))
            value["id"] = "folder-" + window.Id.ToString(CultureInfo.InvariantCulture);
        value["title"] = window.Title;
        value["incognito"] = window.IsIncognito;
        value[history ? "tabs" : "links"] = new JsonArray(window.Tabs.Select(tab => WriteTab(tab, history)).ToArray());
        return value;
    }

    private static JsonObject WriteTab(Tab tab, bool history)
    {
        var value = Metadata(tab.BackupMetadata);
        if (history)
            value["id"] ??= tab.Id;
        else if (value["id"] is not JsonValue id || !id.TryGetValue<string>(out _))
            value["id"] = "link-" + tab.Id.ToString(CultureInfo.InvariantCulture);
        value["url"] = tab.Url;
        value["title"] = tab.Title;
        value["pinned"] = tab.IsPinned;
        return value;
    }

    public static string RestoreKey(JsonElement source, SessionType type)
    {
        var identity = source.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number
            ? id.GetRawText() : source.GetRawText();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return $"{(type == SessionType.Previous ? "history" : "collection")}:{Convert.ToHexString(hash)}";
    }

    public static string? ReadSessionMetadata(JsonElement source, SessionType type) => type == SessionType.Previous
        ? ReadMetadata(source, "id", "instant", "type", "updated")
        : ReadMetadata(source, "id", "description", "sourceId", "sourceTitle", "sourceType", "touched", "pinned");

    public static string? ReadWindowMetadata(JsonElement source) =>
        ReadMetadata(source, "id", "description", "type", "state", "top", "left", "width", "height", "focused", "alwaysOnTop", "tabGroups");

    public static string? ReadTabMetadata(JsonElement source) =>
        ReadMetadata(source, "id", "favIconUrl", "titleOriginal", "description", "userDescription", "groupId", "active");

    private static string? ReadMetadata(JsonElement source, params string[] keys)
    {
        if (source.ValueKind != JsonValueKind.Object) return null;
        var value = new JsonObject();
        foreach (var key in keys)
            if (source.TryGetProperty(key, out var item) && (item.ValueKind is
                JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ||
                key == "tabGroups" && item.ValueKind == JsonValueKind.Array))
                value[key] = JsonNode.Parse(item.GetRawText());
        return value.Count == 0 ? null : value.ToJsonString();
    }

    private static JsonObject Metadata(string? text) => text is not null && JsonNode.Parse(text) is JsonObject value
        ? value : new JsonObject();

    private static long Epoch(DateTime value) =>
        new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

}
