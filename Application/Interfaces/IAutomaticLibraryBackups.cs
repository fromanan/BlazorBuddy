using Application.Data.Models;

namespace Application.Interfaces;

public interface IAutomaticLibraryBackups
{
    Task<AutomaticLibraryBackup[]> ListBackupsAsync();
    Task<List<Session>> RestoreBackupAsync(int version);
}

public sealed record AutomaticLibraryBackup(int Version, DateTimeOffset Created, int Count);
