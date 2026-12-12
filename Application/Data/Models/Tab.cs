using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Application.Interfaces;

namespace Application.Data.Models;

[Table("Tabs")]
public class Tab : IEntity<Tab>
{
    #region Data Members

    [DatabaseGenerated(DatabaseGeneratedOption.Identity), Key, Column("id")]
    public int Id { get; set; }
    
    [Column("sort_position")]
    public int SortPosition { get; set; }

    [NotMapped]
    public int? BrowserId { get; set; }

    [NotMapped]
    public bool IsBookmarked { get; set; }

    [Column("backup_metadata")]
    public string? BackupMetadata { get; set; }

    [Column("title")]
    public string? Title { get; set; }
    
    [Column("is_pinned")]
    public bool IsPinned { get; set; }

    [Column("url")]
    public string? Url { get; set; }
    
    [ForeignKey(nameof(Window)), Column("window_id")]
    public int WindowId { get; set; }

    #endregion
    
    #region Constructors

    // Default Constructor
    public Tab() { }

    // Copy Constructor
    public Tab(Tab other)
    {
        BackupMetadata = other.BackupMetadata;
        Id = -1; //< Do not copy the id, this will cause database conflicts
        Title = other.Title;
        Url = other.Url;
        IsPinned = other.IsPinned;
    }

    #endregion

    #region Public Methods

    public Tab Copy()
    {
        return new Tab(this);
    }

    #endregion
}
