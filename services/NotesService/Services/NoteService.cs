using Microsoft.EntityFrameworkCore;
using NotesService.Data;
using NotesService.DTOs;
using NotesService.Models;

namespace NotesService.Services;

public class NoteValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public class NoteService
{
    private const int MaxTags = 20;
    private const int MaxTagLength = 50;
    public static readonly TimeSpan TrashRetention = TimeSpan.FromDays(30);

    private readonly NotesDbContext _db;
    private readonly TimeProvider _time;

    public NoteService(NotesDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    public async Task<PagedResult<NoteDto>> QueryAsync(string userId, NoteQueryDto q)
    {
        var notes = UserNotes(userId);

        notes = q.View switch
        {
            NoteView.Archived => notes.Where(n => n.DeletedAt == null && n.IsArchived),
            NoteView.Trash => notes.Where(n => n.DeletedAt != null),
            NoteView.All => notes.Where(n => n.DeletedAt == null),
            _ => notes.Where(n => n.DeletedAt == null && !n.IsArchived)
        };

        if (q.Pinned is { } pinned)
            notes = notes.Where(n => n.IsPinned == pinned);
        if (q.Color is { } color)
            notes = notes.Where(n => n.Color == color);
        if (q.TaskId is { } taskId)
            notes = notes.Where(n => n.TaskId == taskId);
        if (!string.IsNullOrWhiteSpace(q.Tag))
        {
            var tag = NormalizeTag(q.Tag);
            notes = notes.Where(n => n.Tags.Contains(tag));
        }

        var hasSearch = !string.IsNullOrWhiteSpace(q.Search);
        if (hasSearch)
        {
            var search = q.Search!.Trim();
            var pattern = $"%{search}%";
            // Full-text (stemmed: "meeting" finds "meetings") plus substring on the title for partial words
            notes = notes.Where(n => n.SearchVector.Matches(EF.Functions.WebSearchToTsQuery("english", search))
                                     || EF.Functions.ILike(n.Title, pattern));
        }

        var total = await notes.CountAsync();

        IOrderedQueryable<Note> ordered = q.View == NoteView.Trash
            ? notes.OrderByDescending(n => n.DeletedAt)
            : hasSearch
                ? notes.OrderByDescending(n => n.SearchVector.Rank(EF.Functions.WebSearchToTsQuery("english", q.Search!.Trim())))
                : notes.OrderByDescending(n => n.IsPinned);
        ordered = ordered.ThenByDescending(n => n.UpdatedAt);

        var items = await ordered
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .AsNoTracking()
            .Select(ToDtoExpr)
            .ToListAsync();

        return new PagedResult<NoteDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<NoteDto?> GetAsync(string userId, Guid id)
        => await UserNotes(userId).Where(n => n.Id == id).Select(ToDtoExpr).FirstOrDefaultAsync();

    public async Task<List<string>> GetTagsAsync(string userId)
        => await UserNotes(userId)
            .Where(n => n.DeletedAt == null)
            .SelectMany(n => n.Tags)
            .Distinct()
            .OrderBy(t => t)
            .ToListAsync();

    public async Task<NoteDto> CreateAsync(string userId, CreateNoteDto dto)
    {
        var note = new Note
        {
            UserId = userId,
            Title = dto.Title?.Trim() ?? string.Empty,
            Content = dto.Content ?? string.Empty,
            Color = dto.Color,
            Tags = NormalizeTags(dto.Tags),
            TaskId = dto.TaskId,
            IsPinned = dto.IsPinned,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        EnsureNotEmpty(note);

        _db.Notes.Add(note);
        await _db.SaveChangesAsync();
        return ToDto(note);
    }

    public async Task<NoteDto?> UpdateAsync(string userId, Guid id, UpdateNoteDto dto)
    {
        var note = await FindActiveAsync(userId, id);
        if (note is null) return null;

        note.Title = dto.Title?.Trim() ?? string.Empty;
        note.Content = dto.Content ?? string.Empty;
        note.Color = dto.Color;
        note.Tags = NormalizeTags(dto.Tags);
        note.TaskId = dto.TaskId;
        note.IsPinned = dto.IsPinned;
        EnsureNotEmpty(note);

        note.UpdatedAt = Now;
        await _db.SaveChangesAsync();
        return ToDto(note);
    }

    public Task<NoteDto?> SetPinnedAsync(string userId, Guid id, bool pinned)
        => ModifyAsync(userId, id, n => n.IsPinned = pinned);

    public Task<NoteDto?> SetArchivedAsync(string userId, Guid id, bool archived)
        => ModifyAsync(userId, id, n =>
        {
            n.IsArchived = archived;
            // Archived notes don't stay pinned to the top
            if (archived) n.IsPinned = false;
        });

    public async Task<NoteDto?> DuplicateAsync(string userId, Guid id)
    {
        var source = await FindActiveAsync(userId, id);
        if (source is null) return null;

        var copy = new Note
        {
            UserId = userId,
            Title = source.Title.Length == 0 ? string.Empty : Truncate($"{source.Title} (copy)", 200),
            Content = source.Content,
            Color = source.Color,
            Tags = [.. source.Tags],
            TaskId = source.TaskId,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        _db.Notes.Add(copy);
        await _db.SaveChangesAsync();
        return ToDto(copy);
    }

    /// <summary>Moves to trash, or deletes for good when <paramref name="permanent"/> (or already in trash).</summary>
    public async Task<bool> DeleteAsync(string userId, Guid id, bool permanent)
    {
        var note = await UserNotes(userId).FirstOrDefaultAsync(n => n.Id == id);
        if (note is null) return false;

        if (permanent || note.DeletedAt is not null)
            _db.Notes.Remove(note);
        else
        {
            note.DeletedAt = Now;
            note.IsPinned = false;
        }

        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<NoteDto?> RestoreAsync(string userId, Guid id)
    {
        var note = await UserNotes(userId).FirstOrDefaultAsync(n => n.Id == id && n.DeletedAt != null);
        if (note is null) return null;

        note.DeletedAt = null;
        note.UpdatedAt = Now;
        await _db.SaveChangesAsync();
        return ToDto(note);
    }

    public async Task<int> EmptyTrashAsync(string userId)
        => await UserNotes(userId).Where(n => n.DeletedAt != null).ExecuteDeleteAsync();

    // ---------- Helpers ----------

    private IQueryable<Note> UserNotes(string userId) => _db.Notes.Where(n => n.UserId == userId);

    private Task<Note?> FindActiveAsync(string userId, Guid id)
        => UserNotes(userId).FirstOrDefaultAsync(n => n.Id == id && n.DeletedAt == null);

    private async Task<NoteDto?> ModifyAsync(string userId, Guid id, Action<Note> change)
    {
        var note = await FindActiveAsync(userId, id);
        if (note is null) return null;

        change(note);
        note.UpdatedAt = Now;
        await _db.SaveChangesAsync();
        return ToDto(note);
    }

    private static void EnsureNotEmpty(Note note)
    {
        if (string.IsNullOrWhiteSpace(note.Title) && string.IsNullOrWhiteSpace(note.Content))
            throw new NoteValidationException(nameof(Note.Content), "A note needs a title or some content.");
    }

    private static List<string> NormalizeTags(IEnumerable<string>? tags)
    {
        var result = (tags ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(NormalizeTag)
            .Distinct()
            .ToList();

        if (result.Count > MaxTags)
            throw new NoteValidationException(nameof(Note.Tags), $"A note can have at most {MaxTags} tags.");
        if (result.Any(t => t.Length > MaxTagLength))
            throw new NoteValidationException(nameof(Note.Tags), $"Tags can be at most {MaxTagLength} characters.");
        return result;
    }

    private static string NormalizeTag(string tag) => tag.Trim().ToLowerInvariant();

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static readonly System.Linq.Expressions.Expression<Func<Note, NoteDto>> ToDtoExpr = n => new NoteDto(
        n.Id, n.Title, n.Content, n.Color, n.Tags, n.TaskId, n.IsPinned, n.IsArchived,
        n.DeletedAt, n.CreatedAt, n.UpdatedAt);

    private static readonly Func<Note, NoteDto> ToDto = ToDtoExpr.Compile();
}
