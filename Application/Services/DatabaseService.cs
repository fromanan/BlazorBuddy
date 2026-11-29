using Application.Data;
using Application.Data.Exceptions;
using Application.Data.Models;
using Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Application.Services;

public class DatabaseService : IDatabaseService
{
    private readonly IDbContextFactory<RootContext> _factory;
    private readonly Lazy<Task> _migration;

    public DatabaseService(IDbContextFactory<RootContext> factory)
    {
        _factory = factory;
        _migration = new Lazy<Task>(MigrateAsync);
    }

    public async Task AddSessionsAsync(IReadOnlyList<Session> sessions)
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        AddSessions(context, sessions);
        await SaveLibraryChangesAsync(context);
    }

    public async Task<List<Session>> RestoreSessionsAsync(IReadOnlyList<Session> sessions)
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var restored = new List<Session>();
        foreach (var batch in sessions.DistinctBy(session => session.RestoreKey).Chunk(500))
        {
            var keys = batch.Select(session => session.RestoreKey).ToArray();
            var existing = (await context.Sessions.Where(session => keys.Contains(session.RestoreKey))
                .Select(session => session.RestoreKey).ToListAsync()).ToHashSet();
            restored.AddRange(batch.Where(session => !existing.Contains(session.RestoreKey)));
        }
        AddSessions(context, restored);
        await SaveLibraryChangesAsync(context);
        await transaction.CommitAsync();
        return restored;
    }

    private static async Task SaveLibraryChangesAsync(RootContext context)
    {
        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException exception)
        {
            throw new DatabaseException("Could not update the library.", exception);
        }
    }

    private static void AddSessions(RootContext context, IReadOnlyList<Session> sessions)
    {
        foreach (var session in sessions)
        {
            NormalizeOrder(session);
            session.Id = 0;
            foreach (var window in session.Windows)
            {
                window.Id = 0;
                foreach (var tab in window.Tabs)
                    tab.Id = 0;
            }
        }
        context.Sessions.AddRange(sessions);
    }

    public async Task MergeHistoryAsync(List<Session> snapshots, int? maxSnapshots = null, int? maxAgeDays = null)
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var keys = snapshots.Select(snapshot => snapshot.SourceKey).ToArray();
        var existing = await context.Sessions.Where(session => keys.Contains(session.SourceKey))
            .Select(session => session.SourceKey).ToListAsync();
        foreach (var snapshot in snapshots.Where(snapshot => !existing.Contains(snapshot.SourceKey)))
        {
            NormalizeOrder(snapshot);
            context.Sessions.Add(snapshot);
        }
        await context.SaveChangesAsync();
        if (maxSnapshots is int count && maxAgeDays is int days)
        {
            var automatic = context.Sessions.Where(session =>
                session.SourceKey != null && session.SessionType == SessionType.Previous);
            var cutoff = DateTime.UtcNow.AddDays(-days);
            await automatic.Where(session => session.LastChange < cutoff).ExecuteDeleteAsync();
            var excess = automatic.OrderByDescending(session => session.LastChange).ThenByDescending(session => session.Id)
                .Skip(count).Select(session => session.Id);
            await automatic.Where(session => excess.Contains(session.Id)).ExecuteDeleteAsync();
        }
        await transaction.CommitAsync();
    }

    public Task<List<Session>> GetSessionsAsync() => ReadSessionsAsync(includeDeletedCollections: false);

    public Task<List<Session>> GetBackupSessionsAsync() => ReadSessionsAsync(includeDeletedCollections: true);

    private async Task<List<Session>> ReadSessionsAsync(bool includeDeletedCollections)
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Sessions.AsNoTracking()
            .Where(session => session.SessionType != SessionType.Current && session.SessionType != SessionType.DeletedHistory &&
                (includeDeletedCollections || session.SessionType != SessionType.DeletedCollection))
            .OrderBy(session => session.Id)
            .Include(session => session.Windows.OrderBy(window => window.SortPosition).ThenBy(window => window.Id))
            .ThenInclude(window => window.Tabs.OrderBy(tab => tab.SortPosition).ThenBy(tab => tab.Id))
            .AsSplitQuery()
            .ToListAsync();
    }

    public async Task<Session?> EditSessionAsync(int id, Action<Session> edit)
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        var session = await context.Sessions.Include(value => value.Windows.OrderBy(window => window.SortPosition).ThenBy(window => window.Id))
            .ThenInclude(window => window.Tabs.OrderBy(tab => tab.SortPosition).ThenBy(tab => tab.Id))
            .AsSplitQuery().SingleOrDefaultAsync(value => value.Id == id);
        if (session is null)
            return null;

        edit(session);
        NormalizeOrder(session);
        session.LastChange = DateTime.UtcNow;
        await context.SaveChangesAsync();
        return session;
    }

    public async Task DeleteSessionAsync(int id)
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        var entry = await context.Sessions.Include(session => session.Windows)
            .SingleOrDefaultAsync(session => session.Id == id);
        if (entry is null) return;

        if (entry.SessionType is SessionType.Saved or SessionType.Updated)
            entry.SessionType = SessionType.DeletedCollection;
        else if (entry.SessionType == SessionType.Previous && entry.SourceKey is null)
            context.Sessions.Remove(entry);
        else if (entry.SessionType == SessionType.Previous)
        {
            entry.Windows.Clear();
            entry.SessionType = SessionType.DeletedHistory;
        }

        await context.SaveChangesAsync();
    }

    public async Task<(Session Source, Session Destination)?> EditCollectionsAsync(
        int sourceId, int destinationId, Action<Session, Session> edit)
    {
        if (sourceId == destinationId) return null;
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var collections = await context.Sessions
            .Where(session => (session.Id == sourceId || session.Id == destinationId) &&
                (session.SessionType == SessionType.Saved || session.SessionType == SessionType.Updated))
            .Include(session => session.Windows.OrderBy(window => window.SortPosition).ThenBy(window => window.Id))
            .ThenInclude(window => window.Tabs.OrderBy(tab => tab.SortPosition).ThenBy(tab => tab.Id))
            .AsSplitQuery().ToListAsync();
        if (collections.Count != 2) return null;
        var source = collections.Single(session => session.Id == sourceId);
        var destination = collections.Single(session => session.Id == destinationId);
        edit(source, destination);
        foreach (var collection in collections)
        {
            NormalizeOrder(collection);
            collection.LastChange = DateTime.UtcNow;
        }
        await SaveLibraryChangesAsync(context);
        await transaction.CommitAsync();
        return (source, destination);
    }

    public async Task<List<Session>> GetDeletedCollectionsAsync()
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Sessions.AsNoTracking()
            .Where(session => session.SessionType == SessionType.DeletedCollection).ToListAsync();
    }

    public async Task<Session?> RecoverCollectionAsync(int id)
    {
        await _migration.Value;
        await using var context = await _factory.CreateDbContextAsync();
        var entry = await context.Sessions.Where(session => session.SessionType == SessionType.DeletedCollection)
            .Include(session => session.Windows.OrderBy(window => window.SortPosition).ThenBy(window => window.Id))
            .ThenInclude(window => window.Tabs.OrderBy(tab => tab.SortPosition).ThenBy(tab => tab.Id))
            .AsSplitQuery().SingleOrDefaultAsync(session => session.Id == id);
        if (entry is null) return null;
        entry.SessionType = SessionType.Saved;
        await context.SaveChangesAsync();
        return entry;
    }

    private static void NormalizeOrder(Session session)
    {
        for (var windowIndex = 0; windowIndex < session.Windows.Count; windowIndex++)
        {
            var window = session.Windows[windowIndex];
            window.SortPosition = windowIndex;
            for (var tabIndex = 0; tabIndex < window.Tabs.Count; tabIndex++)
                window.Tabs[tabIndex].SortPosition = tabIndex;
        }
    }

    private async Task MigrateAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        await context.Database.MigrateAsync();
    }

    public static string InitializeEnvironment(IConfiguration configuration)
    {
        var template = configuration.GetValue<string>("DatabasePath")
            ?? throw new DatabaseException("Failed to load database path");
        var path = Path.GetFullPath(string.Format(template, FileSystem.Path.LocalAppData));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }
}
