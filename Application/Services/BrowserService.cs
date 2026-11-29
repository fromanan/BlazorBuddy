using System.Text.Json;
using Application.Data.Models;
using Application.Interfaces;
using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components;

namespace Application.Services;

public class BrowserService : IBrowserService
{
    private readonly IJSRuntime _js;
    private readonly NavigationManager _navigation;
    private readonly string? _extensionId;
    private readonly string? _pairingCode;

    public BrowserService(IJSRuntime js, IConfiguration configuration, NavigationManager navigation)
    {
        _js = js;
        _navigation = navigation;
        _extensionId = configuration["BrowserCompanion:ExtensionId"];
        _pairingCode = configuration["BrowserCompanion:PairingCode"];
    }

    public bool IsConfigured => new Uri(_navigation.Uri).IsLoopback && !string.IsNullOrWhiteSpace(_extensionId) &&
                                !string.IsNullOrWhiteSpace(_pairingCode);

    public Task<List<Window>> CaptureAsync() => ReadAsync<List<Window>>("capture");

    public Task<BrowserHistory> ReadHistoryAsync() => ReadAsync<BrowserHistory>("history");

    private async Task<T> ReadAsync<T>(string kind)
    {
        await using var source = await SendAsync<IJSStreamReference>(kind);
        await using var stream = await source.OpenReadStreamAsync(25 * 1024 * 1024);
        return await JsonSerializer.DeserializeAsync<T>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new JsonException("The browser companion returned an empty response.");
    }

    public async Task<int> RestoreAsync(Session session, string destination)
    {
        var windows = session.Windows.Select(window => new
        {
            window.IsIncognito,
            Tabs = window.Tabs.Where(tab => FileService.CanNavigate(tab.Url))
                .Select(tab => new { tab.Url, tab.IsPinned }).ToArray()
        }).Where(window => window.Tabs.Length > 0).ToArray();
        if (windows.Length == 0)
            throw new InvalidOperationException("This collection has no HTTP or HTTPS links to open.");

        return await SendAsync<int>("restore", destination, windows);
    }

    private ValueTask<T> SendAsync<T>(string kind, string? destination = null, object? windows = null)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Connect the BlazorBuddy browser companion first.");
        return _js.InvokeAsync<T>("blazorBuddyBrowser", _extensionId, new
        {
            Kind = kind, Code = _pairingCode, Destination = destination, Windows = windows
        });
    }
}
