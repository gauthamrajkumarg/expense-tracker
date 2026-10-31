using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Organization;

namespace ExpenseTracker.Application.Organization;

public sealed class CategorizationService(ICategorizationRepository repository, ICategoryRepository categories,
    TimeProvider timeProvider)
{
    public Task<IReadOnlyList<CategorizationRule>> ListAsync(UserIdentity owner, CancellationToken cancellationToken) =>
        repository.ListRulesAsync(owner, cancellationToken);

    public async Task<CategorizationRule> CreateAsync(UserIdentity owner, CategorizationRuleDraft draft,
        CancellationToken cancellationToken)
    {
        var category = await Category(owner, draft.CategoryId, cancellationToken);
        var rule = CategorizationRule.Create(Key(owner), draft.Name, draft.MatchField, draft.MatchText,
            draft.TransactionType, category, draft.Priority, timeProvider.GetUtcNow());
        await repository.CreateRuleAsync(owner, rule, cancellationToken);
        return rule;
    }

    public async Task<CategorizationPreview> PreviewAsync(UserIdentity owner, CategorizationRuleDraft draft,
        CancellationToken cancellationToken)
    {
        var category = await Category(owner, draft.CategoryId, cancellationToken);
        var rule = CategorizationRule.Create(Key(owner), draft.Name, draft.MatchField, draft.MatchText,
            draft.TransactionType, category, draft.Priority, timeProvider.GetUtcNow());
        var matches = (await repository.ListCandidatesAsync(owner, rule.TransactionType, cancellationToken))
            .Where(rule.Matches).ToArray();
        return new(rule, matches.Length, matches.Take(50).Select(t => new CategorizationPreviewItem(
            t.Id, t.OccurredOn, t.Merchant, t.Note, t.CategoryId, t.Version, t.CategoryAssignmentSource)).ToArray());
    }

    public async Task<CategorizationRule> UpdateAsync(UserIdentity owner, Guid ruleId,
        CategorizationRuleDraft draft, long version, CancellationToken cancellationToken)
    {
        var current = await repository.FindRuleAsync(owner, ruleId, cancellationToken) ?? throw new LedgerNotFoundException();
        var category = await Category(owner, draft.CategoryId, cancellationToken);
        var updated = current.Update(draft.Name, draft.MatchField, draft.MatchText, draft.TransactionType,
            category, draft.Priority, version, timeProvider.GetUtcNow());
        if (!await repository.TryUpdateRuleAsync(owner, updated, version, cancellationToken))
            throw new LedgerConflictException("The categorization rule changed. Reload and retry.");
        return updated;
    }

    public async Task<CategorizationRule> DisableAsync(UserIdentity owner, Guid ruleId, long version,
        CancellationToken cancellationToken)
    {
        var current = await repository.FindRuleAsync(owner, ruleId, cancellationToken) ?? throw new LedgerNotFoundException();
        var disabled = current.Disable(version, timeProvider.GetUtcNow());
        if (!await repository.TryUpdateRuleAsync(owner, disabled, version, cancellationToken))
            throw new LedgerConflictException("The categorization rule changed. Reload and retry.");
        return disabled;
    }

    public async Task<CategorizationApplyResult> ApplyAsync(UserIdentity owner, Guid ruleId,
        CancellationToken cancellationToken)
    {
        var rule = await repository.FindRuleAsync(owner, ruleId, cancellationToken) ?? throw new LedgerNotFoundException();
        var category = await Category(owner, rule.CategoryId, cancellationToken);
        var matches = (await repository.ListCandidatesAsync(owner, rule.TransactionType, cancellationToken))
            .Where(rule.Matches).ToArray();
        var applied = 0;
        foreach (var transaction in matches)
        {
            if (transaction.AppliedRuleId == rule.Id &&
                (transaction.CategoryAssignmentSource == "manual" || transaction.CategoryId == rule.CategoryId)) continue;
            if (await repository.TryAssignAsync(owner, transaction.Id, transaction.Version, category, rule.Id,
                timeProvider.GetUtcNow(), cancellationToken)) applied++;
        }
        return new(rule.Id, matches.Length, applied);
    }

    private async Task<Domain.Categories.Category> Category(UserIdentity owner, Guid id, CancellationToken ct) =>
        await categories.FindAsync(owner, id, ct) ?? throw new LedgerNotFoundException();

    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
}
