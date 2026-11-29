using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Application.Extensions;
using Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Application.Data.Models;

[Table("Sessions")]
[PrimaryKey(nameof(Id))]
public class Session : IEntity<Session>
{
    #region Data Members
    
    public const string DEFAULT_NAME = "Unnamed session";

    [DatabaseGenerated(DatabaseGeneratedOption.Identity), Key, Column("id")]
    public int Id { get; set; } = -1;
    
    [Column("backup_metadata")]
    public string? BackupMetadata { get; set; }

    [Column("title")]
    public string? Title { get; set; }
    
    [Column("backup_id")]
    public string BackupId { get; set; } = Guid.NewGuid().ToString("N");

    [Column("restore_key")]
    public string? RestoreKey { get; set; }

    [Column("source_key")]
    public string? SourceKey { get; set; }

    [Column("is_pinned")]
    public bool IsPinned { get; set; }

    [Column("color")]
    public string? Color { get; set; }

    [Column("last_change")]
    public DateTime LastChange { get; set; }
    
    [Column("created")]
    public DateTime? Created { get; set; }
    
    [Column("session_type")]
    public SessionType SessionType { get; set; }
    
    public List<Window> Windows { get; set; } = new();

    #endregion
    
    #region Properties
    
    public int WindowCount => Windows.Count;
    
    public int TabCount => Windows.Sum(w => w.TabCount);

    #endregion

    #region Constructors

    // Default Constructor
    public Session() { }

    // Copy Constructor
    public Session(Session other)
    {
        Id = -1; //< Do not copy the id, this will cause database conflicts
        Title = other.Title;
        Color = other.Color;
        LastChange = other.LastChange;
        SessionType = other.SessionType;
        Windows = other.Windows.Copy().ToList();
    }

    #endregion

    #region Public Methods

    public Session Copy()
    {
        return new Session(this);
    }

    #endregion
}