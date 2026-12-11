using BuildingBlocks.Contracts;

namespace BuildingBlocks.Messaging;

/// <summary>
/// The envelope TaskService posts to CalendarService when it delivers a task event.
/// Delivery is at-least-once (the sender's outbox retries until the receiver acks),
/// and the receiver is idempotent, so duplicates are safe.
/// </summary>
public sealed record TaskEventEnvelope(Guid EventId, string EventType, TaskEventPayload Payload);

/// <summary>Header carrying the shared secret that authenticates service-to-service calls.</summary>
public static class InternalEventHeaders
{
    public const string Token = "X-Internal-Token";
}
