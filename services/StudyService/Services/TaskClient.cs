using System.Net.Http.Json;

namespace StudyService.Services;

/// <summary>
/// Best-effort calls to TaskService's internal endpoint (review tasks). Failures are
/// logged and swallowed: the review still exists and mirrors to the calendar via the
/// outbox, so a TaskService outage shouldn't block studying. The next grade retries.
/// </summary>
public class TaskClient(IHttpClientFactory httpFactory, ILogger<TaskClient> logger)
{
    private sealed record CreatedTask(Guid Id);

    public async Task<Guid?> CreateReviewTaskAsync(
        string userId, string title, DateTimeOffset dueAt, CancellationToken ct = default)
    {
        try
        {
            var client = httpFactory.CreateClient("tasks");
            var start = dueAt.AddMinutes(-25);
            using var response = await client.PostAsJsonAsync("/internal/tasks", new
            {
                UserId = userId,
                Title = $"Review: {title}",
                Description = "Spaced-repetition review from StudyService.",
                StartDate = start,
                DueDate = (DateTimeOffset?)dueAt,
                IsAllDay = false,
                EstimatedMinutes = 25,
                Tags = new[] { "study-review" }
            }, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("TaskService rejected review task for {Title}: {Status}", title, response.StatusCode);
                return null;
            }
            var created = await response.Content.ReadFromJsonAsync<CreatedTask>(ct);
            return created?.Id;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "TaskService unreachable while creating review task for {Title}", title);
            return null;
        }
    }

    public async Task SetTaskStatusAsync(string userId, Guid taskId, string status, CancellationToken ct = default)
    {
        try
        {
            var client = httpFactory.CreateClient("tasks");
            using var response = await client.PatchAsJsonAsync($"/internal/tasks/{taskId}/status",
                new { UserId = userId, Status = status }, ct);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("TaskService status {Status} for task {TaskId} returned {Code}",
                    status, taskId, response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "TaskService unreachable while updating task {TaskId}", taskId);
        }
    }
}
