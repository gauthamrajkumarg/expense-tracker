using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Domain.Transactions;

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
        var candidates = await repository.ListCandidatesAsync(owner, rule.TransactionType, cancellationToken);
        var matches = candidates.Where(rule.Matches).ToArray();
        var rules = (await repository.ListRulesAsync(owner, cancellationToken)).Where(x => x.IsEnabled)
            .Append(rule).OrderBy(x => x.Priority).ThenBy(x => x.CreatedAt).ThenBy(x => x.Id).ToArray();
        var protectedCount = matches.Count(x => TransactionAssignmentSource.IsProtected(x.CategoryAssignmentSource));
        var eligible = matches.Where(x => !TransactionAssignmentSource.IsProtected(x.CategoryAssignmentSource)).ToArray();
        var winning = eligible.Count(x => Winner(rules, x)?.Id == rule.Id);
        var shadowed = eligible.Length - winning;
        return new(rule, matches.Length, matches.Take(50).Select(t => new CategorizationPreviewItem(
            t.Id, t.OccurredOn, t.Merchant, t.Note, t.CategoryId, t.Version, t.CategoryAssignmentSource)).ToArray(),
            winning, shadowed, protectedCount);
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
        var rules = (await repository.ListRulesAsync(owner, cancellationToken)).Where(x => x.IsEnabled)
            .OrderBy(x => x.Priority).ThenBy(x => x.CreatedAt).ThenBy(x => x.Id).ToArray();
        var matches = (await repository.ListCandidatesAsync(owner, rule.TransactionType, cancellationToken))
            .Where(rule.Matches).ToArray();
        var applied = 0;
        var protectedCount = 0;
        var shadowed = 0;
        foreach (var transaction in matches)
        {
            if (TransactionAssignmentSource.IsProtected(transaction.CategoryAssignmentSource)) { protectedCount++; continue; }
            if (Winner(rules, transaction)?.Id != rule.Id) { shadowed++; continue; }
            if (transaction.AppliedRuleId == rule.Id && transaction.CategoryId == rule.CategoryId) continue;
            var classified = transaction.ApplyClassification(category, transaction.IsTaxDeductible,
                transaction.IsReimbursable, TransactionAssignmentSource.Rule, rule.Id, "rule_applied", null,
                transaction.Version, timeProvider.GetUtcNow());
            if (await repository.TryAssignAsync(owner, classified, transaction.Version, cancellationToken)) applied++;
        }
        return new(rule.Id, matches.Length, applied, protectedCount, shadowed, applied);
    }

    private async Task<Domain.Categories.Category> Category(UserIdentity owner, Guid id, CancellationToken ct) =>
        await categories.FindAsync(owner, id, ct) ?? throw new LedgerNotFoundException();

    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);

    private static CategorizationRule? Winner(IEnumerable<CategorizationRule> rules, FinancialTransaction transaction) =>
        rules.FirstOrDefault(x => x.Matches(transaction));
}
