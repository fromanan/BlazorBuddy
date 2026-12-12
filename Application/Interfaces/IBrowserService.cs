using Application.Data.Models;

namespace Application.Interfaces;

public interface IBrowserService
{
    bool IsConfigured { get; }
    bool SupportsLiveControls => false;
    Task<bool> ShouldConfirmAsync(string setting) => Task.FromResult(true);
    Task ControlAsync(string action, Window window, IReadOnlyList<Tab> tabs) =>
        throw new NotSupportedException("Live controls require the standalone extension.");
    Task<List<Window>> CaptureAsync();
    Task<BrowserHistory> ReadHistoryAsync();
    Task<int> RestoreAsync(Session session, string destination);
}

public sealed record BrowserHistory(List<Session> Snapshots, int MaxSnapshots, int MaxAgeDays, bool PrivateProfile);
