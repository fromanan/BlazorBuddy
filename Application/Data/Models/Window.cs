using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Application.Extensions;
using Application.Interfaces;

namespace Application.Data.Models;

[Table("Windows")]
public class Window : IEntity<Window>
{
    #region Data Member
    
    [DatabaseGenerated(DatabaseGeneratedOption.Identity), Key, Column("id")]
    public int Id { get; set; }

    [Column("sort_position")]
    public int SortPosition { get; set; }

    [NotMapped]
    public int? BrowserId { get; set; }

    [Column("backup_metadata")]
    public string? BackupMetadata { get; set; }

    [Column("title")]
    public string Title { get; set; } = "Window";
    
    [NotMapped]
    public bool IsCurrentWindow { get; set; }
    
    [Column("is_incognito")]
    public bool IsIncognito { get; set; }
    
    public List<Tab> Tabs { get; set; } = new();
    
    [ForeignKey(nameof(Session)), Column("session_id")]
    public int SessionId { get; set; }

    #endregion
    
    #region Properties
    
    public int TabCount => Tabs.Count;

    public string SelectedWindowClass => $"{(IsCurrentWindow ? "selected-window" : string.Empty)}";
    
    public string WindowTitleClass => $"window-title{(IsCurrentWindow ? " highlight-accent" : string.Empty)}";

    #endregion
    
    #region Constructors

    // Default Constructor
    public Window() { }

    // Copy Constructor
    public Window(Window other)
    {
        BackupMetadata = other.BackupMetadata;
        Id = -1; //< Do not copy the id, this will cause database conflicts
        Title = other.Title is "Current Window" ? "Window" : other.Title;
        IsIncognito = other.IsIncognito;
        Tabs = other.Tabs.Copy().ToList();
    }

    #endregion

    #region Public Methods

    public Window Copy()
    {
        return new Window(this);
    }

    #endregion
}