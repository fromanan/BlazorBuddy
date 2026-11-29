using Application.Data.Models;
using Application.Interfaces;
using Microsoft.JSInterop;

namespace Application.Services;

public sealed class ExtensionBrowserService(IJSRuntime js) : IBrowserService
{
    public bool IsConfigured => true;
    public Task<List<Window>> CaptureAsync() => SendAsync<List<Window>>("capture");
    public Task<BrowserHistory> ReadHistoryAsync() => SendAsync<BrowserHistory>("history");

    public Task<int> RestoreAsync(Session session, string destination)
    {
        var windows = session.Windows.Select(window => new
        {
            window.IsIncognito,
            Tabs = window.Tabs.Where(tab => FileService.CanNavigate(tab.Url))
                .Select(tab => new { tab.Url, tab.IsPinned }).ToArray()
        }).Where(window => window.Tabs.Length > 0).ToArray();

        if (windows.Length == 0)
            throw new InvalidOperationException("This collection has no HTTP or HTTPS links to open.");

        return SendAsync<int>("restore", destination, windows);
    }

    private async Task<T> SendAsync<T>(string kind, string? destination = null, object? windows = null) =>
        await js.InvokeAsync<T>("blazorBuddyExtension.send", new { kind, destination, windows });
}
