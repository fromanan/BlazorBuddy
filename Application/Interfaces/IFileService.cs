namespace Application.Interfaces;

public interface IFileService
{
    Task ExportAsync();
    Task ExportAsync(string format);
    Task ExportSelectionAsync(string format, IReadOnlyList<Application.Data.Models.Session> sessions, string destination);
    Task BackupAsync();
}
