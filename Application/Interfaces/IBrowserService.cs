using Application.Data.Models;

namespace Application.Interfaces;

public interface IBrowserService
{
    bool IsConfigured { get; }
    Task<List<Window>> CaptureAsync();
    Task<BrowserHistory> ReadHistoryAsync();
    Task<int> RestoreAsync(Session session, string destination);
}

public sealed record BrowserHistory(List<Session> Snapshots, int MaxSnapshots, int MaxAgeDays, bool PrivateProfile);
