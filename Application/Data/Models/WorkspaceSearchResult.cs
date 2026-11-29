namespace Application.Data.Models;

public sealed record WorkspaceSearchResult(int SessionId, string Collection, string Kind, string Title,
    int FolderIndex = -1, int LinkIndex = -1);
