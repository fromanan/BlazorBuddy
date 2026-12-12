using Application.Data;
using Application.Data.Models;
using Microsoft.AspNetCore.Components;

namespace Application.Interfaces;

public interface ISessionService : IUpdateTrigger
{
    #region Events

    event Action<int> SelectionChanged;
    
    event Action SessionsUpdated;

    #endregion

    #region Properties

    public int SelectedSessionId { get; }
    
    public Session SelectedSession { get; }

    #endregion

    #region Methods

    Task Initialize(IDatabaseService databaseService);

    void UpdateSelection(int id);
    void SelectFromLink(string? backupId);
    bool HasActiveSearch { get; }
    Task MoveFolderAsync(int sessionId, int folderId, int direction);
    Task MoveLinkAsync(int sessionId, int folderId, int linkId, int direction);
    void UpdateSearch(string? query);
    IReadOnlyList<WorkspaceSearchResult> FindSearchResults(SortOrder sortOrder);
    Task MergeHistoryAsync(BrowserHistory history);
    void SetCurrentWindows(List<Window> windows);

    Task AddSession(Session session);
    
    void CloseSession(int sessionId);

    Task CloseWindow(int sessionId, int windowId);

    void SaveAndCloseWindow(int sessionId, int windowId);

    Task CloseTab(int sessionId, int windowId, int tabId);

    Task RenameWindow(int sessionId, int windowId, string? newName);

    Task OrganizeSessionAsync(int sessionId, bool pinned, string? color);
    Task RemoveSelectedLinksAsync(int sessionId, IReadOnlySet<int> linkIds);
    Task UnifySelectedLinksAsync(int sessionId, IReadOnlySet<int> linkIds);
    Task<int> MoveSelectedLinksAsync(int sourceId, int destinationId, IReadOnlySet<int> linkIds);
    Task<int> PasteLinksAsync(int sessionId, string contents);
    Task RenameSession(int sessionId, string? newName);

    Task DuplicateSession(int sessionId, string? newName);

    Task DeleteSession(int sessionId);
    Task RecoverCollectionAsync(int sessionId);

    Task UnifyWindows(int sessionId);

    void OverwriteSession(int sessionId, int otherSessionId = -1);

    Task SaveSession(int sessionId, string? name = null);

    Task SaveSession(Session session, string? name = null);
    
    Task SaveCurrentSession(string? name = null);

    Task<int> ImportSession(string fileContents, bool? titleUrlPairs = null, bool backupOnly = false);
    Task<int> RestoreAutomaticBackupAsync(int version);
    
    RenderFragment RenderSessionGroup(SessionType type);

    RenderFragment? RenderSession(int id);

    #endregion
}
