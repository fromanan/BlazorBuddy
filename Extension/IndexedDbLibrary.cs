using Application.Data;
using Application.Data.Exceptions;
using Application.Data.Models;
using Application.Interfaces;
using Microsoft.JSInterop;

namespace Application.Services;

public sealed class IndexedDbLibrary(IJSRuntime js) : IDatabaseService, IAutomaticLibraryBackups
{
    private Task<LibraryState> ReadAsync() => js.InvokeAsync<LibraryState>("blazorBuddyLibrary.read").AsTask();

    private async Task<T> ChangeAsync<T>(Func<LibraryState, T> update)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                var state = await ReadAsync();
                var version = state.Version;
                var result = update(state);
                state.Version++;
                if (await js.InvokeAsync<bool>("blazorBuddyLibrary.write", version, state))
                    return result;
            }
            catch (JSException exception)
            {
                throw new DatabaseException("Could not update the extension library.", exception);
            }
        }
        throw new DatabaseException("The library changed in another tab. Try the operation again.");
    }

    public Task AddSessionsAsync(IReadOnlyList<Session> sessions) => ChangeAsync(state =>
    {
        foreach (var session in sessions)
            Add(state, session);
        return true;
    });

    public Task<List<Session>> RestoreSessionsAsync(IReadOnlyList<Session> sessions) => ChangeAsync(state =>
    {
        var known = state.Sessions.Select(session => session.RestoreKey).OfType<string>().ToHashSet();
        var restored = new List<Session>();
        foreach (var session in sessions)
        {
            if (session.RestoreKey is not null && !known.Add(session.RestoreKey))
                continue;
            Add(state, session);
            restored.Add(session);
        }
        return restored;
    });

    public Task<AutomaticLibraryBackup[]> ListBackupsAsync() =>
        js.InvokeAsync<AutomaticLibraryBackup[]>("blazorBuddyLibrary.listBackups").AsTask();

    public async Task<List<Session>> RestoreBackupAsync(int version)
    {
        var backup = await js.InvokeAsync<List<Session>?>("blazorBuddyLibrary.readBackup", version);
        if (backup is null)
            throw new DatabaseException("This automatic backup has expired. Refresh the backup list.");

        return await ChangeAsync(state =>
        {
            var ids = state.Sessions.Select(session => session.BackupId).ToHashSet();
            var restoreKeys = state.Sessions.Select(session => session.RestoreKey).OfType<string>().ToHashSet();
            var sourceKeys = state.Sessions.Select(session => session.SourceKey).OfType<string>().ToHashSet();
            var restored = new List<Session>();
            foreach (var session in backup)
            {
                if (session.SessionType is SessionType.Current or SessionType.DeletedHistory ||
                    ids.Contains(session.BackupId) ||
                    (session.RestoreKey is not null && restoreKeys.Contains(session.RestoreKey)) ||
                    (session.SourceKey is not null && sourceKeys.Contains(session.SourceKey)))
                    continue;

                Add(state, session);
                restored.Add(session);
                ids.Add(session.BackupId);
                if (session.RestoreKey is not null) restoreKeys.Add(session.RestoreKey);
                if (session.SourceKey is not null) sourceKeys.Add(session.SourceKey);
            }
            return restored;
        });
    }

    public Task<List<Session>> GetSessionsAsync() => ReadSessionsAsync(includeDeletedCollections: false);

    public Task<List<Session>> GetBackupSessionsAsync() => ReadSessionsAsync(includeDeletedCollections: true);

    private async Task<List<Session>> ReadSessionsAsync(bool includeDeletedCollections) =>
        (await ReadAsync()).Sessions.Where(session => session.SessionType is not
            (SessionType.Current or SessionType.DeletedHistory) &&
            (includeDeletedCollections || session.SessionType != SessionType.DeletedCollection))
            .OrderBy(session => session.Id).ToList();

    public Task MergeHistoryAsync(List<Session> snapshots, int? maxSnapshots = null, int? maxAgeDays = null) =>
        ChangeAsync(state =>
        {
            var known = state.Sessions.Select(session => session.SourceKey).OfType<string>().ToHashSet();
            foreach (var snapshot in snapshots)
                if (snapshot.SourceKey is not null && known.Add(snapshot.SourceKey))
                    Add(state, snapshot);

            if (maxSnapshots is int count && maxAgeDays is int days)
            {
                var cutoff = DateTime.UtcNow.AddDays(-days);
                var automatic = state.Sessions.Where(session => session.SourceKey is not null &&
                    session.SessionType == SessionType.Previous);
                var retained = automatic.Where(session => session.LastChange >= cutoff)
                    .OrderByDescending(session => session.LastChange).ThenByDescending(session => session.Id)
                    .Take(count).Select(session => session.Id).ToHashSet();
                foreach (var expired in automatic.Where(session => !retained.Contains(session.Id)).ToList())
                    state.Sessions.Remove(expired);
            }
            return true;
        });

    public Task<Session?> EditSessionAsync(int id, Action<Session> edit) => ChangeAsync(state =>
    {
        var session = state.Sessions.Find(session => session.Id == id);
        if (session is null)
            return null;
        edit(session);
        UpdateCollection(state, session);
        return session;
    });

    public Task DeleteSessionAsync(int id) => ChangeAsync(state =>
    {
        var session = state.Sessions.Find(session => session.Id == id);
        if (session?.SourceKey is not null)
        {
            session.Windows.Clear();
            session.SessionType = SessionType.DeletedHistory;
        }
        else if (session?.SessionType is SessionType.Saved or SessionType.Updated)
            session.SessionType = SessionType.DeletedCollection;
        else if (session?.SessionType == SessionType.Previous)
            state.Sessions.Remove(session);
        return true;
    });

    public Task<(Session Source, Session Destination)?> EditCollectionsAsync(
        int sourceId, int destinationId, Action<Session, Session> edit) =>
        ChangeAsync<(Session Source, Session Destination)?>(state =>
        {
            if (sourceId == destinationId) return null;
            var source = state.Sessions.Find(session => session.Id == sourceId &&
                session.SessionType is SessionType.Saved or SessionType.Updated);
            var destination = state.Sessions.Find(session => session.Id == destinationId &&
                session.SessionType is SessionType.Saved or SessionType.Updated);
            if (source is null || destination is null) return null;
            edit(source, destination);
            UpdateCollection(state, source);
            UpdateCollection(state, destination);
            return (source, destination);
        });

    public async Task<List<Session>> GetDeletedCollectionsAsync() => (await ReadAsync()).Sessions
        .Where(session => session.SessionType == SessionType.DeletedCollection).ToList();

    public Task<Session?> RecoverCollectionAsync(int id) => ChangeAsync(state =>
    {
        var session = state.Sessions.Find(item => item.Id == id && item.SessionType == SessionType.DeletedCollection);
        if (session is not null) session.SessionType = SessionType.Saved;
        return session;
    });

    private static void UpdateCollection(LibraryState state, Session collection)
    {
        collection.LastChange = DateTime.UtcNow;
        foreach (var folder in collection.Windows)
        {
            if (folder.Id <= 0) folder.Id = state.NextId++;
            folder.SessionId = collection.Id;
            foreach (var link in folder.Tabs)
            {
                if (link.Id <= 0) link.Id = state.NextId++;
                link.WindowId = folder.Id;
            }
        }
    }

    private static void Add(LibraryState state, Session session)
    {
        session.Id = state.NextId++;
        foreach (var folder in session.Windows)
        {
            folder.Id = state.NextId++;
            folder.SessionId = session.Id;
            foreach (var link in folder.Tabs)
            {
                link.Id = state.NextId++;
                link.WindowId = folder.Id;
            }
        }
        state.Sessions.Add(session);
    }

    public sealed class LibraryState
    {
        public int Version { get; set; }
        public int NextId { get; set; } = 1;
        public List<Session> Sessions { get; set; } = new();
    }
}
