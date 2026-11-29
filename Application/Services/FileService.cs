using System.Text.Json;
using System.Text.RegularExpressions;
using Application.Data;
using Application.Data.Models;
using Application.Interfaces;
using Microsoft.JSInterop;
using Microsoft.VisualBasic.FileIO;

namespace Application.Services;

public class FileService : IFileService
{
    private readonly IDatabaseService _database;
    private readonly IJSRuntime _js;

    public FileService(IDatabaseService database, IJSRuntime js)
    {
        _database = database;
        _js = js;
    }

    public Task ExportAsync() => ExportAsync("json");

    private static object CollectionData(IEnumerable<Session> sessions)
    {
        var collections = sessions
            .Select(session => new
            {
                title = session.Title,
                color = session.Color,
                pinned = session.IsPinned,
                folders = session.Windows.Select(window => new
                {
                    title = window.Title,
                    incognito = window.IsIncognito,
                    links = window.Tabs.Select(tab => new { title = tab.Title, url = tab.Url, pinned = tab.IsPinned })
                })
            });
        return new { collections };
    }

    public async Task ExportAsync(string format)
    {
        var sessions = (await _database.GetSessionsAsync())
            .OrderBy(session => session.Created ?? session.LastChange).ToList();
        await ExportSelectionAsync(format, sessions, "download");
    }

    public async Task ExportSelectionAsync(string format, IReadOnlyList<Session> sessions, string destination)
    {
        var collections = sessions.Where(session => session.SessionType is SessionType.Saved or SessionType.Updated).ToList();
        var (extension, mime, contents) = format == "json"
            ? ("json", "application/json", JsonSerializer.Serialize(CollectionData(collections)))
            : CollectionFormats.Export(format, collections);
        var filename = $"blazorbuddy-collections-{DateTime.UtcNow:yyyy-MM-dd-HHmmss}.{extension}";
        if (destination == "download")
        {
            await _js.InvokeVoidAsync("blazorBuddyDownload", filename, contents, mime);
            return;
        }
        await using var module = await _js.InvokeAsync<IJSObjectReference>("import", "./js/selection-transfer.js");
        await module.InvokeVoidAsync("writeExport", destination, filename, contents, mime);
    }

    public async Task BackupAsync()
    {
        var sessions = await _database.GetBackupSessionsAsync();
        await DownloadAsync("backup", SessionBuddyBackup.Create(sessions));
    }

    private ValueTask DownloadAsync(string kind, object data) => _js.InvokeVoidAsync(
        "blazorBuddyDownload", $"blazorbuddy-{kind}-{DateTime.UtcNow:yyyy-MM-dd-HHmmss}.json",
        JsonSerializer.Serialize(data));

    public static IReadOnlyList<Session> Parse(string input, bool? titleUrlPairs = null, bool backupOnly = false)
    {
        input = input.Trim().TrimStart('\uFEFF').TrimStart();
        var now = DateTime.UtcNow;
        if (backupOnly && !input.StartsWith('{'))
            throw new FormatException("Select a Session Buddy or BlazorBuddy backup JSON file.");
        if (titleUrlPairs is not null)
        {
            var explicitText = CollectionFormats.ReadText(input, now, titleUrlPairs);
            if (explicitText.Count == 0)
                throw new FormatException("The text does not match the selected URL format.");
            return explicitText;
        }

        var sessions = new List<Session>();
        if (input.StartsWith('{') || Regex.IsMatch(input, """^\[\s*(?:[\[{"\]]|null)"""))
        {
            using var document = JsonDocument.Parse(input);
            var root = document.RootElement;
            if (backupOnly && !SessionBuddyBackup.IsBackup(root))
                throw new FormatException("Select a Session Buddy or BlazorBuddy backup JSON file.");
            var collections = Property(root, "collections", "sessions", "savedSessions");
            var history = Property(root, "history", "events", "previousSessions");
            if (collections.ValueKind == JsonValueKind.Array || history.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in Items(collections).Where(item => item.ValueKind == JsonValueKind.Object))
                {
                    var type = String(item, "type");
                    if (type == "current")
                        continue;
                    sessions.Add(ReadSession(item, type == "previous" ? SessionType.Previous : SessionType.Saved, now, backupOnly));
                }
                sessions.AddRange(Items(history).Where(item => item.ValueKind == JsonValueKind.Object)
                    .Select(item => ReadSession(item, SessionType.Previous, now, backupOnly)));
                if (backupOnly)
                    sessions.AddRange(Items(Property(root, SessionBuddyBackup.DeletedCollectionsProperty))
                        .Where(item => item.ValueKind == JsonValueKind.Object)
                        .Select(item => ReadSession(item, SessionType.DeletedCollection, now, restoring: true)));
            }
            else if (root.ValueKind == JsonValueKind.Array)
            {
                var items = Items(root).ToList();
                if (items.Any(item => Property(item, "url").ValueKind == JsonValueKind.String ||
                                      item.ValueKind == JsonValueKind.String))
                    sessions.Add(FromTabs(ReadTabs(root), now));
                else if (items.Any(item => Property(item, "links", "tabs", "units").ValueKind == JsonValueKind.Array) &&
                         items.All(item => Property(item, "folders", "windows", "groups").ValueKind != JsonValueKind.Array))
                {
                    var imported = FromTabs(new(), now);
                    imported.Windows = items.Select(ReadWindow).ToList();
                    sessions.Add(imported);
                }
                else
                    sessions.AddRange(items.Select(item => ReadSession(item, SessionType.Saved, now)));
            }
            else
                sessions.Add(ReadSession(root, SessionType.Saved, now));
        }
        else if (LooksLikeCsv(input))
        {
            sessions.AddRange(ReadCsv(input, now));
        }
        else
        {
            var structured = CollectionFormats.ReadText(input, now);
            if (structured.Count > 0)
                return structured;

            var tabs = CollectionFormats.ReadMarkup(input);
            if (tabs.Count == 0)
                tabs = Regex.Matches(input, """https?://[^\s<>"']+""", RegexOptions.IgnoreCase)
                .Select(match => match.Value.TrimEnd('.', ',', ';', ')', ']', '}'))
                .Where(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
                .Select(url => new Tab { Title = url, Url = url }).ToList();
            if (tabs.Count > 0)
                sessions.Add(FromTabs(tabs, now));
        }

        if (sessions.Count == 0)
            throw new FormatException("The file contains no collections or links.");
        return sessions;
    }

    private static bool LooksLikeCsv(string input)
    {
        var first = input.Split('\n', 2)[0];
        return first.Contains(',') && first.Split(',').Any(field =>
            field.Trim().Trim('"').Equals("url", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<Session> ReadCsv(string input, DateTime now)
    {
        using var reader = new TextFieldParser(new StringReader(input)) { TrimWhiteSpace = false };
        reader.SetDelimiters(",");
        var rows = new List<(string Collection, string Folder, Tab Tab)>();
        try
        {
            var header = (reader.ReadFields() ?? Array.Empty<string>()).Select(field => field.Trim().ToLowerInvariant()).ToArray();
            var urlIndex = Array.IndexOf(header, "url");
            var titleIndex = Array.IndexOf(header, "title");
            var pinnedIndex = Array.IndexOf(header, "pinned");
            var collectionIndex = Array.FindIndex(header, field => field is "collection" or "session");
            var folderIndex = Array.FindIndex(header, field => field is "folder" or "window");
            if (urlIndex < 0 || (collectionIndex >= 0 && folderIndex < 0))
                throw new FormatException("CSV requires a URL column and a folder or window column when collections are named.");

            while (!reader.EndOfData)
            {
                var fields = reader.ReadFields() ?? Array.Empty<string>();
                string? Read(int index) => index >= 0 && index < fields.Length ? fields[index].Trim() : null;
                var url = Read(urlIndex);
                if (string.IsNullOrWhiteSpace(url))
                    throw new FormatException("A CSV row is missing its URL.");
                var collection = Read(collectionIndex);
                var folder = Read(folderIndex);
                if ((collectionIndex >= 0 && string.IsNullOrEmpty(collection)) ||
                    (folderIndex >= 0 && string.IsNullOrEmpty(folder)))
                    throw new FormatException("A CSV row is missing its collection or folder name.");
                var title = Read(titleIndex);
                rows.Add((collection ?? "Imported links", folder ?? "Window", new Tab
                {
                    Title = string.IsNullOrEmpty(title) ? url : title,
                    Url = url,
                    IsPinned = bool.TryParse(Read(pinnedIndex), out var pinned) && pinned
                }));
            }
        }
        catch (MalformedLineException exception)
        {
            throw new FormatException("A CSV row contains malformed fields.", exception);
        }

        return rows.GroupBy(row => row.Collection).Select(collection => new Session
        {
            Title = collection.Key,
            Created = now,
            LastChange = now,
            SessionType = SessionType.Saved,
            Windows = collection.GroupBy(row => row.Folder).Select(folder => new Window
            {
                Title = folder.Key,
                Tabs = folder.Select(row => row.Tab).ToList()
            }).ToList()
        }).ToList();
    }

    private static Session FromTabs(List<Tab> tabs, DateTime now) => new()
    {
        Title = "Imported links", Created = now, LastChange = now, SessionType = SessionType.Saved,
        Windows = new() { new Window { Tabs = tabs } }
    };

    private static Session ReadSession(JsonElement item, SessionType type, DateTime now, bool restoring = false)
    {
        var folders = Property(item, "folders", "windows", "groups");
        var links = Property(item, "links", "tabs", "units");
        if (type != SessionType.Previous && folders.ValueKind != JsonValueKind.Array && links.ValueKind != JsonValueKind.Array)
            throw new FormatException("A collection is missing its folders or tabs.");

        var created = ReadDate(Property(item, "created")) ?? now;
        return new Session
        {
            Title = String(item, "title", "name") ?? (type == SessionType.Saved ? Session.DEFAULT_NAME : null),
            Created = created,
            BackupMetadata = SessionBuddyBackup.ReadSessionMetadata(item, type),
            RestoreKey = restoring ? SessionBuddyBackup.RestoreKey(item, type) : null,
            Color = String(item, "color"),
            IsPinned = restoring && ReadPinned(Property(item, "pinned")),
            LastChange = ReadDate(Property(item, "updated", "modified", "instant")) ?? created,
            SessionType = type,
            Windows = folders.ValueKind == JsonValueKind.Array
                ? Items(folders).Where(folder => Property(folder, "deleted").ValueKind != JsonValueKind.True)
                    .Select(ReadWindow).ToList()
                : links.ValueKind == JsonValueKind.Array ? new() { new Window { Tabs = ReadTabs(links) } } : new()
        };
    }

    private static Window ReadWindow(JsonElement folder)
    {
        var links = Property(folder, "links", "tabs", "units");
        if (links.ValueKind != JsonValueKind.Array)
            throw new FormatException("A folder is missing its links.");

        return new Window
        {
            Title = String(folder, "nx_title", "title", "name") ?? "Window",
            BackupMetadata = SessionBuddyBackup.ReadWindowMetadata(folder),
            IsIncognito = Property(folder, "incognito", "isIncognito").ValueKind == JsonValueKind.True,
            Tabs = ReadTabs(links)
        };
    }

    private static List<Tab> ReadTabs(JsonElement links) => Items(links)
        .Where(link => Property(link, "deleted").ValueKind != JsonValueKind.True)
        .Select(link =>
        {
            var url = link.ValueKind == JsonValueKind.String ? link.GetString() : String(link, "url");
            if (string.IsNullOrWhiteSpace(url))
                throw new FormatException("A link is missing its URL.");
            return new Tab
            {
                Url = url,
                BackupMetadata = SessionBuddyBackup.ReadTabMetadata(link),
                Title = String(link, "nx_title", "title") ?? url,
                IsPinned = ReadPinned(Property(link, "pinned"))
            };
        }).ToList();

    public static bool CanNavigate(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    private static bool ReadPinned(JsonElement value) => value.ValueKind == JsonValueKind.True ||
        (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number > 0);

    private static DateTime? ReadDate(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var date))
            return date.UtcDateTime;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var milliseconds) &&
            milliseconds is >= -62135596800000 and <= 253402300799999)
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
        return null;
    }

    private static string? String(JsonElement item, params string[] names)
    {
        var value = Property(item, names);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static IEnumerable<JsonElement> Items(JsonElement item) =>
        item.ValueKind == JsonValueKind.Array ? item.EnumerateArray() : Enumerable.Empty<JsonElement>();

    private static JsonElement Property(JsonElement item, params string[] names)
    {
        if (item.ValueKind == JsonValueKind.Object)
            foreach (var name in names)
                if (item.TryGetProperty(name, out var value))
                    return value;
        return default;
    }
}
