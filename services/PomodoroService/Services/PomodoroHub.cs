using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PomodoroService.DTOs;

namespace PomodoroService.Services;

/// <summary>
/// Live timer updates. Every device a user has open joins automatically (Clients.User uses the JWT "sub").
/// Server → client messages: "TimerUpdated" (SessionDto or null) and "SessionCompleted" (SessionDto).
/// Connect with: /hubs/pomodoro?access_token=&lt;jwt&gt;
/// </summary>
[Authorize]
public class PomodoroHub : Hub;

public class SubClaimUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User.GetUserId();
}

public class PomodoroNotifier
{
    private readonly IHubContext<PomodoroHub> _hub;

    public PomodoroNotifier(IHubContext<PomodoroHub> hub)
    {
        _hub = hub;
    }

    public Task TimerUpdatedAsync(string userId, SessionDto? session)
        => _hub.Clients.User(userId).SendAsync("TimerUpdated", session);

    public Task SessionCompletedAsync(string userId, SessionDto session)
        => _hub.Clients.User(userId).SendAsync("SessionCompleted", session);
}
