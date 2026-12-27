using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// Plays the sample tickets' lives in date order across all of them, through the real services on a clock set to each
/// moment. Validation, lifecycles and the approval gate all apply, numbers follow the dates, and whatever would happen
/// after the load is left out: that is what makes some tickets still open and some approvals still waiting.
/// </summary>
internal sealed class SampleTimeline
{
    private static readonly EventCause Cause = new(SampleDataSet.ActorName, 0);

    private readonly ServiceDeskDbContext _db;
    private readonly SampleDataSet _data;
    private readonly SampleClock _clock;
    private readonly WorkItemService _workItems;
    private readonly WorkItemAutomation _automation;
    private readonly FulfilmentService _fulfilment;
    private readonly ApprovalStarter _approvals;
    private readonly PriorityQueue<Func<CancellationToken, Task>, (DateTimeOffset At, int Order)> _steps = new();
    private int _added;
    private int _decided;

    public SampleTimeline(ServiceDeskDbContext db, IServiceProvider services, SampleDataSet data)
    {
        _db = db;
        _data = data;
        _clock = new SampleClock(data.Now);
        _workItems = ActivatorUtilities.CreateInstance<WorkItemService>(services, _clock);
        _automation = new WorkItemAutomation(db, _workItems, services.GetRequiredService<ILogger<WorkItemAutomation>>());
        _fulfilment = ActivatorUtilities.CreateInstance<FulfilmentService>(services, _clock, _workItems);
        _approvals = services.GetRequiredService<ApprovalStarter>();
    }

    public async Task PlayAsync(CancellationToken cancellationToken)
    {
        while (_steps.TryDequeue(out var step, out var when))
        {
            _clock.MoveTo(when.At);
            _db.ChangeTracker.Clear();
            await step(cancellationToken);
        }
    }

    public void Add(SampleTicket ticket)
    {
        if (ticket.Raised > _data.Now)
        {
            throw new InvalidOperationException($"Sample ticket '{ticket.Key}' would be raised in the future.");
        }

        At(ticket.Raised, async ct =>
        {
            var requester = Person(ticket.Requester);
            var id = await CreateAsync(ticket.Key, new WorkItemService.NewWorkItem(
                ticket.TypeKey, ticket.Title, ticket.Description, ticket.Priority, requester, requester, Group(ticket.Group),
                ticket.Assignee is null ? null : Person(ticket.Assignee), Ext: null)
            { Itil = ticket.Fields }, ct);
            foreach (var affected in ticket.Affects)
            {
                _data.AddAffected(ticket.Key, affected, ticket.Raised);
            }

            foreach (var step in ticket.Steps)
            {
                At(step.At, token => step switch
                {
                    SampleEdit edit => UpdateAsync(ticket.Key, id, edit.Patch, token),
                    SampleNote note => AddNoteAsync(ticket.Key, id, note, token),
                    SampleApprovalRequest request => RequestApprovalAsync(ticket.Key, id, request.Comment, token),
                    SampleDecision decision => DecideAsync(ticket.Key, id, decision.Verdict, decision.Comment, token),
                    _ => throw new InvalidOperationException($"Sample ticket '{ticket.Key}' has an unknown step."),
                });
            }
        });
    }

    /// <summary>A request from the catalog: approval by the manager if the item needs it, each fulfilment task in turn, then done.</summary>
    public void Add(SampleCatalogRequest request, CatalogItem item, ApprovalPolicy? policy)
    {
        var sample = CatalogSampleData.Items.Single(i => i.Key == request.Item);
        var turn = _added;
        At(request.Submitted, async ct =>
        {
            var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var questions = item.Questions.Select(q => new CatalogOfferQuestionDto(q.Key, q.Label, q.Type, q.Required, q.Help, [.. (q.Options ?? []).Select(o => new CatalogOptionDto(o, o))], q.ShowWhen)).ToList();
            var answers = CatalogForm.Read(questions, request.Answers, errors);
            SampleDataSet.Check(request.Key, errors.Count == 0 ? null : errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal));
            if (item.RequiresJustification && request.Justification is null)
            {
                throw new InvalidOperationException($"Sample request '{request.Key}' needs a justification.");
            }

            var requester = Person(request.Requester);
            var id = await CreateAsync(request.Key, new WorkItemService.NewWorkItem(
                item.TypeKey, item.Name, Description: null, item.Priority, requester, requester, item.AssignmentGroupId, AssigneeId: null, Ext: null)
            {
                Itil = new JsonObject
                {
                    ["businessJustification"] = request.Justification,
                    ["requestedForId"] = request.For is null ? null : Person(request.For).ToString(),
                },
                DefaultChannel = "portal",
                Catalog = new WorkItemService.NewCatalogRequest(item, answers, policy),
            }, ct);
            Continue(id);
        });

        void Continue(Guid id)
        {
            if (policy is null)
            {
                At(request.Submitted, ct => FulfilAsync(id, ct));
                return;
            }

            if (request.Outcome == SampleRequestOutcome.Waiting)
            {
                return;
            }

            var decidedAt = SampleHours.AddWorking(request.Submitted, 4);
            if (request.Outcome == SampleRequestOutcome.Rejected)
            {
                At(decidedAt, async ct =>
                {
                    await DecideAsync(request.Key, id, ApprovalVerdict.Rejected, request.Comment, ct);
                    await UpdateAsync(request.Key, id, SampleFields.End("rejected", "The manager didn't approve it.", "closed"), ct);
                    await _fulfilment.AdvanceAsync(id, ct);
                });
                return;
            }

            At(decidedAt, async ct =>
            {
                await DecideAsync(request.Key, id, ApprovalVerdict.Approved, request.Comment, ct);
                await FulfilAsync(id, ct);
            });
        }

        async Task FulfilAsync(Guid id, CancellationToken cancellationToken)
        {
            var assignee = SampleFields.Member(sample.Group, turn, request.Requester);
            var startAt = SampleHours.AddWorking(_clock.GetUtcNow(), 1.5);
            At(startAt, ct => UpdateAsync(request.Key, id, SampleFields.Start(_data, assignee), ct));
            if (item.Tasks.Count == 0)
            {
                Finish(id, SampleHours.AddWorking(startAt, request.TaskHours));
                return;
            }

            await _fulfilment.AdvanceAsync(id, cancellationToken);
            WorkOn(id, position: 1);
        }

        // The fulfilment service opened this step's task just now; the next one opens when it's done.
        void WorkOn(Guid id, int position)
        {
            var assignee = SampleFields.Member(sample.Tasks[position - 1].Group ?? sample.Group, turn + position, request.Requester);
            var startAt = SampleHours.AddWorking(_clock.GetUtcNow(), 2);
            At(startAt, async ct => await UpdateAsync(request.Key, await TaskAsync(id, position, ct), SampleFields.Start(_data, assignee), ct));
            At(SampleHours.AddWorking(startAt, request.TaskHours), async ct =>
            {
                await UpdateAsync(request.Key, await TaskAsync(id, position, ct), SampleFields.Status("resolved"), ct);
                await _fulfilment.AdvanceAsync(id, ct);
                if (position < item.Tasks.Count)
                {
                    WorkOn(id, position + 1);
                }
                else
                {
                    Finish(id, SampleHours.AddWorking(_clock.GetUtcNow(), 1));
                }
            });
        }

        void Finish(Guid id, DateTimeOffset at)
        {
            At(at, ct => UpdateAsync(request.Key, id, SampleFields.End("fulfilled", request.Done), ct));
            At(SampleHours.AddWorking(at, 30), ct => UpdateAsync(request.Key, id, SampleFields.Status("closed"), ct));
        }
    }

    private void At(DateTimeOffset at, Func<CancellationToken, Task> step)
    {
        // Counted even when left out, so whose turn it is doesn't depend on the time of day.
        _added++;
        if (at <= _data.Now)
        {
            _steps.Enqueue(step, (at, _added));
        }
    }

    private Guid Person(string key) => _data.Get(SampleDataSet.Kinds.Person, key);

    private Guid Group(string key) => _data.Get(SampleDataSet.Kinds.Group, key);

    private async Task<Guid> CreateAsync(string key, WorkItemService.NewWorkItem item, CancellationToken cancellationToken)
    {
        var created = await _workItems.CreateCoreAsync(item, [], Cause, cancellationToken);
        SampleDataSet.Check(key, created.Error?.Errors);
        var id = created.Value!.Item.Id;
        _data.Add(SampleDataSet.Kinds.WorkItem, key, id);
        return id;
    }

    private async Task UpdateAsync(string key, Guid id, JsonObject patch, CancellationToken cancellationToken) =>
        Check(key, await _automation.UpdateAsync(id, patch, Cause, cancellationToken));

    private async Task AddNoteAsync(string key, Guid id, SampleNote note, CancellationToken cancellationToken) =>
        Check(key, await _automation.AddNoteAsync(id, OrderedIds.Next(_clock.GetUtcNow()), note.Body, note.Visibility, Cause, cancellationToken));

    private static void Check(string key, WorkItemCommandResult result)
    {
        // Sample data is fixed, so a refusal means it fell out of step with the code; the tests catch that.
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Sample work item '{key}' couldn't be updated: {string.Join(" ", result.Errors)}");
        }
    }

    private Task<Guid> TaskAsync(Guid requestId, int position, CancellationToken cancellationToken) =>
        _db.FulfilmentSteps.AsNoTracking().Where(s => s.WorkItemId == requestId && s.Position == position).Select(s => s.TaskId!.Value).SingleAsync(cancellationToken);

    /// <summary>As the approval service does for a person: under the covering policy, with approvers who aren't involved.</summary>
    private async Task RequestApprovalAsync(string key, Guid id, string? comment, CancellationToken cancellationToken)
    {
        var item = await _db.WorkItems.AsNoTracking().SingleAsync(w => w.Id == id, cancellationToken);
        var policy = await ApprovalGate.PolicyForAsync(_db, item, cancellationToken)
            ?? throw new InvalidOperationException($"Sample work item '{key}' needs no approval, so none can be asked for.");
        var (approvers, problem) = await _approvals.ResolveAsync(policy, item, item.RequesterId, cancellationToken);
        SampleDataSet.Check(key, problem?.Errors);
        _approvals.Add(policy, item, approvers, item.RequesterId, comment, _clock.GetUtcNow());
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>As the approval service does for an approver, taking turns between those who may still decide the stage.</summary>
    private async Task DecideAsync(string key, Guid id, ApprovalVerdict verdict, string? comment, CancellationToken cancellationToken)
    {
        if (verdict == ApprovalVerdict.Rejected && comment is null)
        {
            throw new InvalidOperationException($"Sample work item '{key}': a rejection says why.");
        }

        var now = _clock.GetUtcNow();
        var item = await _db.WorkItems.AsNoTracking().SingleAsync(w => w.Id == id, cancellationToken);
        var approval = await _db.Approvals.SingleAsync(a => a.WorkItemId == id && a.Status == ApprovalStatus.Pending, cancellationToken);
        var stage = approval.CurrentStage;
        var involved = ApprovalStarter.Involved(item, approval.RequestedById);
        var candidates = (await _db.ApprovalApprovers.AsNoTracking()
                .Where(a => a.ApprovalId == approval.Id && a.Stage == stage && !_db.ApprovalDecisions.Any(d => d.ApprovalId == approval.Id && d.PersonId == a.PersonId))
                .OrderBy(a => a.PersonId).Select(a => a.PersonId).ToListAsync(cancellationToken))
            .Where(p => !involved.Contains(p)).ToList();
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException($"Sample work item '{key}': nobody may decide stage {stage} of its approval.");
        }

        var approver = candidates[_decided++ % candidates.Count];
        _db.ApprovalDecisions.Add(new ApprovalDecision(OrderedIds.Next(now), approval.Id, stage, approver, verdict, comment, now));
        approval.Apply(verdict, now);
        var next = approval.Status == ApprovalStatus.Pending
            ? await _db.ApprovalApprovers.Where(a => a.ApprovalId == approval.Id && a.Stage == approval.CurrentStage).Select(a => a.PersonId).ToListAsync(cancellationToken)
            : [];
        var payload = new WorkItemEvents.ApprovalPayload(
            id, approval.Id, item.TypeKey, approval.Status.ToString(), approval.Status == ApprovalStatus.Rejected ? stage : approval.CurrentStage, next, approver, approval.RequestedById);
        _db.EnqueueEvent(WorkItemEvents.ApprovalDecided, payload, now);
        if (approval.Status != ApprovalStatus.Pending)
        {
            _db.EnqueueEvent(WorkItemEvents.ApprovalCompleted, payload, now);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
