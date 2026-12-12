using System.ComponentModel;
using Application.Data;
using Application.Data.Models;
using Application.Elements;
using Application.Extensions;
using Application.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Application.Services;

public class SessionService : ISessionService
{
    #region Data Members
    
    private IDatabaseService _databaseService = null!;

    private readonly Dictionary<int, Session> _sessionTable = new();


    #endregion
    
    #region Properties

    public int SelectedSessionId { get; private set; }

    public Session SelectedSession => _sessionTable.Count > 0 ? _sessionTable[SelectedSessionId] : _DefaultSession;

    private static readonly Session _DefaultSession = new()
    {
        Title = "Default",
        LastChange = DateTime.MinValue,
        Windows = new List<Window>(),
        SessionType = SessionType.Current,
    };

    #endregion

    #region Events

    public event Action<int> SelectionChanged = delegate {  };
    
    public event Action SessionsUpdated = delegate {  };

    #endregion

    #region Sessions

    private readonly Session _currentSession = new()
    {
        Id = 0, SessionType = SessionType.Current, LastChange = DateTime.Now
    };
    private readonly List<Session> _previousSessions = new();
    private Task? _initialization;
    private string _query = string.Empty;

    private readonly List<Session> _savedSessions = new();

    #endregion
    
    #region Public Methods

    public Task Initialize(IDatabaseService databaseService)
        => _initialization ??= LoadAsync(databaseService);

    private async Task LoadAsync(IDatabaseService databaseService)
    {
        _databaseService = databaseService;
        _sessionTable.Add(0, _currentSession);
        foreach (var session in await databaseService.GetSessionsAsync())
            RegisterSession(session);
        SessionsUpdated();
    }

    public async Task MergeHistoryAsync(BrowserHistory history)
    {
        if (_initialization is null || history.PrivateProfile) return;
        if (history.MaxSnapshots is < 1 or > 500 || history.MaxAgeDays is < 1 or > 365)
            throw new FormatException("Reload the browser companion to use the current recovery protocol.");
        await _initialization;
        var entries = history.Snapshots.Where(snapshot => Guid.TryParse(snapshot.SourceKey, out _) &&
                snapshot.Created.HasValue && snapshot.TabCount > 0)
            .DistinctBy(snapshot => snapshot.SourceKey)
            .ToList();
        foreach (var entry in entries)
        {
            entry.Id = 0;
            entry.LastChange = entry.Created!.Value;
            entry.SessionType = SessionType.Previous;
        }
        await _databaseService.MergeHistoryAsync(entries, history.MaxSnapshots, history.MaxAgeDays);
        var library = await _databaseService.GetSessionsAsync();
        var existing = library.Select(session => session.Id).ToHashSet();
        foreach (var expired in _previousSessions.Where(session => session.SourceKey is not null && !existing.Contains(session.Id)).ToList())
        {
            if (SelectedSessionId == expired.Id) UpdateSelection(0);
            _sessionTable.Remove(expired.Id);
            _previousSessions.Remove(expired);
        }
        foreach (var session in library)
            if (!Exists(session.Id)) RegisterSession(session);
        SessionsUpdated();
    }

    public void SetCurrentWindows(List<Window> windows)
    {
        _currentSession.Windows = windows;
        _currentSession.LastChange = DateTime.Now;
        SessionsUpdated();
    }

    public bool HasActiveSearch => _query.Length > 0;

    public Task MoveFolderAsync(int sessionId, int folderId, int direction) => EditSessionAsync(sessionId, session =>
        MoveOne(session.Windows, session.Windows.FindIndex(folder => folder.Id == folderId), direction));

    public Task MoveLinkAsync(int sessionId, int folderId, int linkId, int direction) => EditSessionAsync(sessionId, session =>
    {
        var folder = session.Windows.Find(window => window.Id == folderId);
        if (folder is not null)
            MoveOne(folder.Tabs, folder.Tabs.FindIndex(tab => tab.Id == linkId), direction);
    });

    private static void MoveOne<T>(List<T> items, int index, int direction)
    {
        if (index < 0 || direction is not (-1 or 1)) return;
        var target = index + direction;
        if (target >= 0 && target < items.Count)
            (items[index], items[target]) = (items[target], items[index]);
    }

    public void UpdateSearch(string? query)
    {
        _query = query?.Trim() ?? string.Empty;
        SessionsUpdated();
    }

    private bool Matches(string? value) =>
        value?.Contains(_query, StringComparison.OrdinalIgnoreCase) == true;

    private bool Matches(Tab tab) => Matches(tab.Title) || Matches(tab.Url);

    private bool Matches(Session session) => _query.Length == 0 || Matches(session.Title) ||
        session.Windows.Any(window => Matches(window.Title) || window.Tabs.Any(Matches));

    public IReadOnlyList<WorkspaceSearchResult> FindSearchResults(SortOrder sortOrder)
    {
        if (!HasActiveSearch) return Array.Empty<WorkspaceSearchResult>();

        return SearchResults(sortOrder).Take(100).ToList();
    }

    private IEnumerable<WorkspaceSearchResult> SearchResults(SortOrder sortOrder)
    {
        foreach (var session in _sessionTable.Values)
        {
            var collection = session.Title ?? GetSessionTitle(session.SessionType);
            if (Matches(collection))
                yield return new(session.Id, collection, "Collection", collection);
            foreach (var (folder, folderIndex) in VisibleWindows(session).Select((folder, index) => (folder, index)))
            {
                if (Matches(folder.Title))
                    yield return new(session.Id, collection, "Folder", folder.Title, folderIndex);
                IEnumerable<Tab> links = sortOrder switch
                {
                    SortOrder.Title => folder.Tabs.OrderBy(link => link.Title, StringComparer.OrdinalIgnoreCase),
                    SortOrder.Url => folder.Tabs.OrderBy(link => link.Url, StringComparer.OrdinalIgnoreCase),
                    _ => folder.Tabs
                };
                foreach (var (link, linkIndex) in links.Select((link, index) => (link, index)))
                    if (Matches(link))
                        yield return new(session.Id, collection, "Link", link.Title ?? link.Url ?? "Link", folderIndex, linkIndex);
            }
        }
    }

    public void UpdateSelection(int id)
    {
        if (id == SelectedSessionId)
            return;
        SelectedSessionId = id;
        SelectionChanged(id);
    }

    public void SelectFromLink(string? backupId)
    {
        var linked = backupId is null ? null : _sessionTable.Values.FirstOrDefault(session =>
            session.Id != 0 && string.Equals(session.BackupId, backupId, StringComparison.Ordinal));
        UpdateSelection(linked?.Id ?? 0);
    }

    public Task AddSession(Session session) => InsertSession(session);

    public async Task SaveCurrentSession(string? name = null)
    {
        await SaveSession(_currentSession, name);
    }

    public void CloseSession(int sessionId)
    {
        Console.WriteLine("Closing session!");
    }

    public Task CloseWindow(int sessionId, int windowId) => EditSessionAsync(sessionId, session =>
        session.Windows.RemoveAll(window => window.Id == windowId));

    public void SaveAndCloseWindow(int sessionId, int windowId)
    {
        Console.WriteLine("Saving & Closing window!");
    }

    public Task CloseTab(int sessionId, int windowId, int tabId) => EditSessionAsync(sessionId, session =>
    {
        session.Windows.Find(window => window.Id == windowId)?.Tabs.RemoveAll(tab => tab.Id == tabId);
    });

    public Task RenameWindow(int sessionId, int windowId, string? newName) => EditSessionAsync(sessionId, session =>
    {
        var window = session.Windows.Find(window => window.Id == windowId);
        if (window is not null && !string.IsNullOrWhiteSpace(newName))
            window.Title = newName.Trim();
    });

    public Task OrganizeSessionAsync(int sessionId, bool pinned, string? color) => EditSessionAsync(sessionId, session =>
    {
        session.IsPinned = pinned;
        session.Color = color;
    });

    public Task RemoveSelectedLinksAsync(int sessionId, IReadOnlySet<int> linkIds) =>
        EditSessionAsync(sessionId, session =>
        {
            foreach (var folder in session.Windows)
                folder.Tabs.RemoveAll(link => linkIds.Contains(link.Id));
        });

    public Task UnifySelectedLinksAsync(int sessionId, IReadOnlySet<int> linkIds) =>
        EditSessionAsync(sessionId, session =>
        {
            var folders = session.Windows.Where(folder => folder.Tabs.Any(link => linkIds.Contains(link.Id))).ToList();
            if (folders.Count < 2) return;
            var destination = folders[0];
            if (folders.Any(folder => folder.IsIncognito != destination.IsIncognito))
                throw new InvalidOperationException("Select links from folders with the same privacy mode.");

            foreach (var folder in folders.Skip(1))
            {
                destination.Tabs.AddRange(folder.Tabs.Where(link => linkIds.Contains(link.Id)));
                folder.Tabs.RemoveAll(link => linkIds.Contains(link.Id));
            }
        });

    public Task RenameSession(int sessionId, string? newName) => EditSessionAsync(sessionId, session =>
        session.Title = string.IsNullOrWhiteSpace(newName) ? Session.DEFAULT_NAME : newName.Trim());

    public async Task<int> MoveSelectedLinksAsync(int sourceId, int destinationId, IReadOnlySet<int> linkIds)
    {
        if (linkIds.Count == 0) return 0;
        var moved = 0;
        var updated = await _databaseService.EditCollectionsAsync(sourceId, destinationId, (source, destination) =>
        {
            moved = 0;
            foreach (var folder in source.Windows)
            {
                var selected = folder.Tabs.Where(link => linkIds.Contains(link.Id)).ToList();
                if (selected.Count == 0) continue;
                destination.Windows.Add(new Window
                {
                    Title = folder.Title,
                    IsIncognito = folder.IsIncognito,
                    BackupMetadata = folder.BackupMetadata,
                    Tabs = selected
                });
                folder.Tabs.RemoveAll(link => linkIds.Contains(link.Id));
                moved += selected.Count;
            }
        });
        if (updated is not { } collections)
            throw new InvalidOperationException("The source or destination collection is no longer available.");
        ReplaceCollection(collections.Source);
        ReplaceCollection(collections.Destination);
        SessionsUpdated();
        return moved;
    }

    public async Task<int> PasteLinksAsync(int sessionId, string contents)
    {
        var folders = FileService.Parse(contents).SelectMany(entry => entry.Windows)
            .Where(folder => folder.Tabs.Count > 0).ToList();
        var count = folders.Sum(folder => folder.Tabs.Count);
        if (count > 0)
            await EditSessionAsync(sessionId, session => session.Windows.AddRange(folders));
        return count;
    }

    public Task DuplicateSession(int sessionId, string? newName)
    {
        var session = _sessionTable.GetValueOrDefault(ResolveId(sessionId));
        return session is null || session.SessionType == SessionType.Current
            ? Task.CompletedTask
            : SaveSession(session, string.IsNullOrWhiteSpace(newName) ? $"{session.Title ?? Session.DEFAULT_NAME} (copy)" : newName);
    }

    public async Task DeleteSession(int sessionId)
    {
        var id = ResolveId(sessionId);
        if (id <= 0 || !_sessionTable.TryGetValue(id, out var session))
            return;
        await _databaseService.DeleteSessionAsync(id);
        _sessionTable.Remove(id);
        _previousSessions.Remove(session);
        _savedSessions.Remove(session);
        if (SelectedSessionId == id)
            UpdateSelection(0);
        SessionsUpdated();
    }

    public async Task RecoverCollectionAsync(int sessionId)
    {
        var recovered = await _databaseService.RecoverCollectionAsync(sessionId);
        if (recovered is null || recovered.SessionType != SessionType.Saved || Exists(recovered.Id))
            return;
        RegisterSession(recovered);
        UpdateSelection(recovered.Id);
        SessionsUpdated();
    }

    public Task UnifyWindows(int sessionId) => EditSessionAsync(sessionId, session =>
    {
        if (session.Windows.Count < 2 || session.Windows.Any(window => window.IsIncognito != session.Windows[0].IsIncognito))
            return;
        var firstWindow = session.Windows[0];
        foreach (var window in session.Windows.Skip(1))
        {
            firstWindow.Tabs.AddRange(window.Tabs);
            window.Tabs.Clear();
        }
        session.Windows.RemoveRange(1, session.Windows.Count - 1);
    });

    private int ResolveId(int id) => id < 0 ? SelectedSessionId : id;

    private async Task EditSessionAsync(int sessionId, Action<Session> edit)
    {
        var id = ResolveId(sessionId);
        if (id <= 0 || !_sessionTable.TryGetValue(id, out var oldSession) || oldSession.SessionType == SessionType.Previous)
            return;
        var updated = await _databaseService.EditSessionAsync(id, edit);
        if (updated is null)
            return;
        ReplaceCollection(updated);
        SessionsUpdated();
    }

    private void ReplaceCollection(Session updated)
    {
        var index = _savedSessions.FindIndex(session => session.Id == updated.Id);
        if (index < 0)
            return;
        _savedSessions[index] = updated;
        _sessionTable[updated.Id] = updated;
    }

    public void OverwriteSession(int sessionId, int otherSessionId = -1)
    {
        Console.WriteLine("Overwriting session!");
    }

    public async Task SaveSession(int sessionId, string? name = null)
    {
        if (!Exists(sessionId))
            return;
        await SaveSession(_sessionTable[sessionId], name);
    }
    
    public async Task SaveSession(Session session, string? name = null)
    {
        Console.WriteLine("Saving session!");

        Session newSession = session.Copy();
        newSession.Title       = name ?? Session.DEFAULT_NAME;
        newSession.Created     = DateTime.Now;
        newSession.SessionType = SessionType.Saved;

        await InsertSession(newSession);
    }

    public async Task<int> ImportSession(string fileContents, bool? titleUrlPairs = null, bool backupOnly = false)
    {
        if (_initialization is null)
            throw new InvalidOperationException("The library is still loading.");
        await _initialization;
        var sessions = FileService.Parse(fileContents, titleUrlPairs, backupOnly);
        if (backupOnly)
            sessions = await _databaseService.RestoreSessionsAsync(sessions);
        else
            await _databaseService.AddSessionsAsync(sessions);
        return RegisterRestoredSessions(sessions);
    }

    public async Task<int> RestoreAutomaticBackupAsync(int version)
    {
        if (_initialization is null)
            throw new InvalidOperationException("The library is still loading.");
        await _initialization;
        if (_databaseService is not IAutomaticLibraryBackups backups)
            throw new InvalidOperationException("Automatic library backups are unavailable.");
        return RegisterRestoredSessions(await backups.RestoreBackupAsync(version), selectFirst: false);
    }

    private int RegisterRestoredSessions(IReadOnlyList<Session> sessions, bool selectFirst = true)
    {
        var visibleSessions = sessions.Where(session => session.SessionType != SessionType.DeletedCollection).ToList();
        foreach (var session in visibleSessions)
            RegisterSession(session);
        if (selectFirst && visibleSessions.Count > 0)
            UpdateSelection(visibleSessions[0].Id);
        SessionsUpdated();
        return sessions.Count;
    }

    #endregion

    #region Private Methods
    
    private bool Exists(int sessionId) => _sessionTable.ContainsKey(sessionId);

    private async Task InsertSession(Session session)
    {
        if (Exists(session.Id))
            return;
        await _databaseService.AddSessionsAsync(new[] { session });
        RegisterSession(session);
        SessionsUpdated();
    }

    private void RegisterSession(Session session)
    {
        _sessionTable.Add(session.Id, session);
        switch (session.SessionType)
        {
            case SessionType.Previous:
                _previousSessions.Add(session);
                break;
            case SessionType.Saved:
            case SessionType.Updated:
                _savedSessions.Add(session);
                break;
            case SessionType.Current:
            default:
                throw new InvalidEnumArgumentException();
        }

    }

    private static string GetSessionTitle(SessionType type)
    {
        return type switch
        {
            SessionType.Current  => "Current Session",
            SessionType.Previous => "Previous Sessions",
            SessionType.Saved    => "Saved Sessions",
            SessionType.Updated  => "Saved Sessions",
            _                    => throw new InvalidEnumArgumentException($"Invalid session type '{type}'")
        };
    }

    private IEnumerable<Session> GetSessionsByType(SessionType type)
    {
        return type switch
        {
            SessionType.Current  => _currentSession.AsEnumerable(),
            SessionType.Previous => _previousSessions.OrderByDescending(session => session.LastChange),
            SessionType.Saved    => _savedSessions.OrderByDescending(session => session.IsPinned),
            SessionType.Updated  => _savedSessions,
            _                    => throw new InvalidEnumArgumentException($"Invalid session type '{type}'")
        };
    }

    #endregion

    #region Rendering

    public RenderFragment RenderSessionGroup(SessionType type)
    {
        return _RenderFragment;

        void _RenderFragment(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SessionGroup>(sequence: 0);
            builder.AddAttribute(sequence: 1, nameof(SessionGroup.Title),        value: GetSessionTitle(type));
            builder.AddAttribute(sequence: 2, nameof(SessionGroup.SessionType),  value: type);
            builder.AddAttribute(sequence: 3, nameof(SessionGroup.ChildContent), value: (RenderFragment)_RenderChildContent);
            builder.CloseComponent();
        }

        void _RenderChildContent(RenderTreeBuilder builder)
        {
            foreach (Session session in GetSessionsByType(type).Where(Matches))
            {
                builder.OpenComponent<SessionRow>(sequence: 4);
                builder.SetKey(session.Id);
                builder.AddAttribute(sequence:  5, nameof(SessionRow.Id),          value: session.Id);
                builder.AddAttribute(sequence:  6, nameof(SessionRow.Title),       value: session.IsPinned ? $"★ {session.Title ?? Session.DEFAULT_NAME}" : session.Title);
                builder.AddAttribute(sequence:  7, nameof(SessionRow.LastChange),  value: session.LastChange);
                builder.AddAttribute(sequence:  8, nameof(SessionRow.TabCount),    value: session.TabCount);
                builder.AddAttribute(sequence:  9, nameof(SessionRow.SessionType), value: session.SessionType);
                builder.AddAttribute(sequence: 10, nameof(SessionRow.Selected),    value: SelectedSessionId == session.Id);
                builder.CloseComponent();
            }
        }
    }

    private List<Window> VisibleWindows(Session session) =>
        _query.Length == 0 || Matches(session.Title) ? session.Windows : session.Windows
            .Select(window => new Window
            {
                Id = window.Id,
                BrowserId = window.BrowserId,
                BackupMetadata = window.BackupMetadata,
                Title = window.Title,
                IsIncognito = window.IsIncognito,
                IsCurrentWindow = window.IsCurrentWindow,
                Tabs = Matches(window.Title) ? window.Tabs : window.Tabs.Where(Matches).ToList()
            })
            .Where(window => Matches(window.Title) || window.Tabs.Count > 0)
            .ToList();

    public RenderFragment? RenderSession(int id)
    {
        if (!_sessionTable.TryGetValue(id, out var session)) return null;
        var windows = VisibleWindows(session);
        return _RenderFragment;

        void _RenderFragment(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SessionLayout>(sequence: 0);
            builder.AddAttribute(sequence: 1, nameof(SessionLayout.Title),       value: session.Title);
            builder.AddAttribute(sequence: 2, nameof(SessionLayout.WindowCount), value: windows.Count);
            builder.AddAttribute(sequence: 3, nameof(SessionLayout.TabCount),    value: windows.Sum(window => window.TabCount));
            builder.AddAttribute(sequence: 4, nameof(SessionLayout.LastChange),  value: session.LastChange);
            builder.AddAttribute(sequence: 5, nameof(SessionLayout.Windows),     value: windows);
            builder.AddAttribute(sequence: 6, nameof(SessionLayout.SessionType), value: session.SessionType);
            builder.AddAttribute(sequence: 7, nameof(SessionLayout.Session), value: session);
            builder.CloseComponent();
        }
    }

    #endregion

    #region IUpdateTrigger Implementation

    public void SubscribeToUpdate(Action updateView)
    {
        SelectionChanged += _ => updateView();
        SessionsUpdated  += updateView;
    }

    #endregion
}
