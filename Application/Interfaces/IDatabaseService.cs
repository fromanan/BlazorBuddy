using Application.Data.Models;

namespace Application.Interfaces;

public interface IDatabaseService
{
    Task AddSessionsAsync(IReadOnlyList<Session> sessions);
    Task<List<Session>> RestoreSessionsAsync(IReadOnlyList<Session> sessions);
    Task<List<Session>> GetSessionsAsync();
    Task<List<Session>> GetBackupSessionsAsync();
    Task MergeHistoryAsync(List<Session> snapshots, int? maxSnapshots = null, int? maxAgeDays = null);
    Task<Session?> EditSessionAsync(int id, Action<Session> edit);
    Task<(Session Source, Session Destination)?> EditCollectionsAsync(int sourceId, int destinationId, Action<Session, Session> edit);
    Task DeleteSessionAsync(int id);
    Task<List<Session>> GetDeletedCollectionsAsync();
    Task<Session?> RecoverCollectionAsync(int id);
}
