namespace Application.Interfaces;

public interface IFileService
{
    Task ExportAsync();
    Task ExportAsync(string format);
    Task BackupAsync();
}
