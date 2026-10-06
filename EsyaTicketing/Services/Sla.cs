using EsyaTicketing.Models;

namespace EsyaTicketing.Services;

public enum SlaState { OnTrack, AtRisk, Breached, Paused, Met, Missed, NotApplicable }

public static class StatusExt
{
    public static readonly TicketStatus[] OpenSet =
    {
        TicketStatus.New, TicketStatus.Acknowledged, TicketStatus.InProgress,
        TicketStatus.WaitingForClient, TicketStatus.OnHold, TicketStatus.Reopened
    };

    public static bool IsOpen(this TicketStatus s) => OpenSet.Contains(s);
    public static bool IsDone(this TicketStatus s) => s is TicketStatus.Resolved or TicketStatus.Closed;
    public static bool IsDiscarded(this TicketStatus s) =>
        s is TicketStatus.Rejected or TicketStatus.Duplicate or TicketStatus.Cancelled;
}

public static class TicketTypes
{
    /// <summary>The four headline categories shown as KPIs on the dashboard.</summary>
    public static readonly TicketType[] Headline =
        { TicketType.Bug, TicketType.Issue, TicketType.NewDevelopment, TicketType.ChangeRequest };

    public static readonly TicketType[] Others =
        { TicketType.ServiceRequest, TicketType.Query, TicketType.DataIssue, TicketType.SecurityFinding };
}

/// <summary>
/// SLA maths. Targets are measured in calendar minutes from SlaStartAt, extended by the time the ticket
/// spent paused (Waiting for Client / On Hold). Business-hour calendars are a planned extension.
/// </summary>
public static class Sla
{
    public static Priority PriorityFor(Severity s) => s switch
    {
        Severity.Critical => Priority.P1,
        Severity.High => Priority.P2,
        Severity.Medium => Priority.P3,
        _ => Priority.P4
    };

    public static Severity SeverityFor(Priority p) => p switch
    {
        Priority.P1 => Severity.Critical,
        Priority.P2 => Severity.High,
        Priority.P3 => Severity.Medium,
        _ => Severity.Low
    };

    public static void Apply(Ticket t, SlaPolicy p)
    {
        t.SlaFirstResponseMinutes = p.FirstResponseMinutes;
        t.SlaResolutionMinutes = p.ResolutionMinutes;
        Recalc(t);
    }

    public static void Recalc(Ticket t)
    {
        var paused = TimeSpan.FromSeconds(t.PausedSeconds);
        t.FirstResponseDue = t.SlaStartAt.AddMinutes(t.SlaFirstResponseMinutes) + paused;
        t.ResolutionDue = t.SlaStartAt.AddMinutes(t.SlaResolutionMinutes) + paused;
        t.SlaAtRiskAt = t.SlaStartAt.AddMinutes(t.SlaResolutionMinutes * 0.75) + paused;
    }

    public static void Pause(Ticket t, DateTime now) => t.PausedAt ??= now;

    public static void Resume(Ticket t, DateTime now)
    {
        if (t.PausedAt is not DateTime since) return;
        t.PausedSeconds += (long)Math.Max(0, (now - since).TotalSeconds);
        t.PausedAt = null;
        Recalc(t);
    }

    public static SlaState State(
        TicketStatus status, DateTime? pausedAt, DateTime resolutionDue, DateTime atRiskAt,
        DateTime? resolvedAt, DateTime? closedAt, DateTime now)
    {
        if (status.IsDiscarded()) return SlaState.NotApplicable;
        if (status.IsDone())
        {
            var doneAt = resolvedAt ?? closedAt ?? now;
            return doneAt <= resolutionDue ? SlaState.Met : SlaState.Missed;
        }
        if (pausedAt != null) return SlaState.Paused;
        if (now > resolutionDue) return SlaState.Breached;
        return now >= atRiskAt ? SlaState.AtRisk : SlaState.OnTrack;
    }

    public static SlaState State(Ticket t, DateTime now) =>
        State(t.Status, t.PausedAt, t.ResolutionDue, t.SlaAtRiskAt, t.ResolvedAt, t.ClosedAt, now);

    public static bool FirstResponseBreached(Ticket t, DateTime now)
    {
        if (t.FirstResponseAt is DateTime fr) return fr > t.FirstResponseDue;
        return t.Status.IsOpen() && t.PausedAt == null && now > t.FirstResponseDue;
    }
}

/// <summary>Configurable transition table. Clients only get confirm / reopen / cancel (see TicketService).</summary>
public static class TicketWorkflow
{
    private static readonly Dictionary<TicketStatus, TicketStatus[]> Esy = new()
    {
        [TicketStatus.New] = new[] { TicketStatus.Acknowledged, TicketStatus.InProgress, TicketStatus.WaitingForClient, TicketStatus.OnHold, TicketStatus.Resolved, TicketStatus.Rejected, TicketStatus.Duplicate },
        [TicketStatus.Acknowledged] = new[] { TicketStatus.InProgress, TicketStatus.WaitingForClient, TicketStatus.OnHold, TicketStatus.Resolved, TicketStatus.Rejected, TicketStatus.Duplicate },
        [TicketStatus.InProgress] = new[] { TicketStatus.WaitingForClient, TicketStatus.OnHold, TicketStatus.Resolved, TicketStatus.Rejected, TicketStatus.Duplicate },
        [TicketStatus.WaitingForClient] = new[] { TicketStatus.InProgress, TicketStatus.OnHold, TicketStatus.Resolved },
        [TicketStatus.OnHold] = new[] { TicketStatus.InProgress, TicketStatus.WaitingForClient, TicketStatus.Resolved },
        [TicketStatus.Reopened] = new[] { TicketStatus.Acknowledged, TicketStatus.InProgress, TicketStatus.WaitingForClient, TicketStatus.OnHold, TicketStatus.Resolved },
        [TicketStatus.Resolved] = new[] { TicketStatus.InProgress, TicketStatus.Closed, TicketStatus.Reopened },
        [TicketStatus.Closed] = new[] { TicketStatus.Reopened },
    };

    /// <param name="canClose">Product Owner / Esyasoft Admin: may close and reopen closed tickets.</param>
    public static IReadOnlyList<TicketStatus> EsyasoftNext(TicketStatus from, bool canClose)
    {
        var list = Esy.TryGetValue(from, out var next) ? next.ToList() : new List<TicketStatus>();
        if (!canClose)
        {
            list.Remove(TicketStatus.Closed);
            list.Remove(TicketStatus.Reopened);
        }
        return list;
    }
}
