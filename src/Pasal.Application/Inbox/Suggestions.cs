using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Ai;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

public enum SuggestOutcome
{
    Ready,
    NothingToAnswer,
    NotFound,
    Unavailable,
}

public sealed record SuggestionDto(
    Guid Id, Guid AnswersMessageId, string Text, IReadOnlyList<string> Sources, bool NeedsCheck, SuggestionStatus Status)
{
    public static SuggestionDto From(AiSuggestion s) => new(s.Id, s.AnswersMessageId, s.Text, s.Sources, s.NeedsCheck, s.Status);
}

public sealed record SuggestReplyResult(SuggestOutcome Outcome, SuggestionDto? Suggestion = null);

/// <summary>
/// Drafts a reply to the customer's latest message. Asking twice returns the same draft
/// without another AI call, unless <paramref name="Again"/> is set.
/// </summary>
public sealed record SuggestReplyCommand(Guid ConversationId, bool Again) : IRequest<SuggestReplyResult>;

public sealed class SuggestReplyHandler(IPasalDb db, IAiAssistant ai, TimeProvider clock)
    : IRequestHandler<SuggestReplyCommand, SuggestReplyResult>
{
    public async Task<SuggestReplyResult> Handle(SuggestReplyCommand request, CancellationToken cancellationToken)
    {
        var last = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == request.ConversationId)
            .OrderByDescending(m => m.Sequence)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null)
        {
            return new SuggestReplyResult(SuggestOutcome.NotFound);
        }

        if (last.Direction == MessageDirection.Outbound)
        {
            return new SuggestReplyResult(SuggestOutcome.NothingToAnswer);
        }

        if (!request.Again && await db.Suggestions
            .Where(s => s.AnswersMessageId == last.Id)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken) is { } existing)
        {
            return new SuggestReplyResult(SuggestOutcome.Ready, SuggestionDto.From(existing));
        }

        if (!ai.IsEnabled)
        {
            return new SuggestReplyResult(SuggestOutcome.Unavailable);
        }

        var conversation = await ConversationHistory.UpToAsync(db, last, cancellationToken);
        // A fixed order keeps the prompt identical between calls, so it can be cached.
        var shop = new ShopKnowledge(
            await db.Products.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken),
            await db.FaqEntries.AsNoTracking().OrderBy(f => f.Id).ToListAsync(cancellationToken));

        DraftReply draft;
        try
        {
            draft = await ai.DraftReplyAsync(conversation, shop, cancellationToken);
        }
        catch (AiException)
        {
            return new SuggestReplyResult(SuggestOutcome.Unavailable);
        }

        var (sources, needsCheck) = GroundingCheck.Check(draft, shop, conversation);
        foreach (var old in await db.Suggestions
            .Where(s => s.ConversationId == request.ConversationId && s.Status == SuggestionStatus.Proposed)
            .ToListAsync(cancellationToken))
        {
            old.Discard();
        }

        var suggestion = AiSuggestion.Propose(request.ConversationId, last.Id, draft.Text, sources, needsCheck, clock.GetUtcNow());
        db.Suggestions.Add(suggestion);
        await db.SaveChangesAsync(cancellationToken);
        return new SuggestReplyResult(SuggestOutcome.Ready, SuggestionDto.From(suggestion));
    }
}

public sealed record DiscardSuggestionCommand(Guid ConversationId, Guid SuggestionId) : IRequest<bool>;

public sealed class DiscardSuggestionHandler(IPasalDb db) : IRequestHandler<DiscardSuggestionCommand, bool>
{
    public async Task<bool> Handle(DiscardSuggestionCommand request, CancellationToken cancellationToken)
    {
        var suggestion = await db.Suggestions.FirstOrDefaultAsync(
            s => s.Id == request.SuggestionId && s.ConversationId == request.ConversationId, cancellationToken);
        if (suggestion is null)
        {
            return false;
        }

        suggestion.Discard();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
