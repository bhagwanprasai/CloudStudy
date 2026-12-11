using System.ComponentModel.DataAnnotations;
using NotesService.Models;

namespace NotesService.DTOs;

public record CreateNoteDto(
    [StringLength(200)] string? Title,
    [StringLength(20_000)] string? Content,
    NoteColor Color = NoteColor.Default,
    List<string>? Tags = null,
    Guid? TaskId = null,
    bool IsPinned = false);

// Full replace of the editable fields (PUT semantics)
public record UpdateNoteDto(
    [StringLength(200)] string? Title,
    [StringLength(20_000)] string? Content,
    NoteColor Color,
    List<string>? Tags,
    Guid? TaskId,
    bool IsPinned);

public enum NoteView
{
    // Not archived, not in trash
    Active,
    Archived,
    Trash,
    // Active + archived
    All
}

public class NoteQueryDto
{
    public NoteView View { get; set; } = NoteView.Active;
    public string? Search { get; set; }
    public string? Tag { get; set; }
    public NoteColor? Color { get; set; }
    public bool? Pinned { get; set; }
    public Guid? TaskId { get; set; }

    [Range(1, int.MaxValue)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;
}

public record NoteDto(
    Guid Id,
    string Title,
    string Content,
    NoteColor Color,
    List<string> Tags,
    Guid? TaskId,
    bool IsPinned,
    bool IsArchived,
    DateTimeOffset? DeletedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public record PagedResult<T>(List<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}
