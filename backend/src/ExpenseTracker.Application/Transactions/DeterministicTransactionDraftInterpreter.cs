using System.Globalization;
using System.Text.RegularExpressions;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Application.Transactions;

public sealed class DeterministicTransactionDraftInterpreter(IFinancialAccountRepository accounts, ICategoryRepository categories,
    ITransactionRepository history, IUserProfileRepository profiles) : ITransactionDraftInterpreter
{
    public const int MaximumTextLength = 500;
    private const string ReviewWarning = "Review this suggestion before saving.";
    private static readonly Regex UnsupportedOperations = Rule(@"\b(transfer|transfers|split|splits|refund|refunds|fee|fees|plus|minus|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|hundred|thousand)\b");
    private static readonly Regex TailCurrencyTokens = Rule(@"(?<![\p{L}])[A-Z]{3}(?![\p{L}])|[€£₹฿$¥]");
    // Anchored, intentionally narrow grammar: no extraction from arbitrary prose or OCR.
    private static readonly Regex SingleTransaction = Rule(
        @"^\s*(?:(?<type>expense|spent|paid|income|earned|received|salary)\s*)?" +
        @"(?:(?<prefix>[A-Z]{3}|[€£₹฿$¥])\s*)?(?<amount>[0-9]+(?:[.,][0-9]+)?)?" +
        @"(?:\s*(?<suffix>[A-Z]{3}|[€£₹฿$¥]))?" +
        @"(?:\s+at\s+(?<merchant>[\p{L}][\p{L} .'-]*?))?" +
        @"(?:\s+on\s+(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2}))?" +
        @"(?:\s+(?:account:\s*(?<account>[\p{L}][\p{L} .'-]*?)|category:\s*(?<category>[\p{L}][\p{L} .'-]*?))){0,2}\s*$");

    public async Task<TransactionDraft> InterpretAsync(UserIdentity owner, InterpretTransactionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > MaximumTextLength)
            throw new DomainValidationException("text", "Enter between 1 and 500 characters.");
        var text = request.Text.Trim();
        if (request.Text.Any(char.IsControl) || UnsupportedOperations.IsMatch(text)) return UnsupportedDraft();
        var match = SingleTransaction.Match(text);
        if (!match.Success || match.Groups["account"].Captures.Count > 1 || match.Groups["category"].Captures.Count > 1)
            return UnsupportedDraft();
        // Optional name tails cannot hide another currency or override the amount's
        // currency. Recognize only complete reserved tokens, not name substrings.
        if (ContainsReservedCurrency(match.Groups["merchant"].Value)
            || ContainsReservedCurrency(match.Groups["account"].Value)
            || ContainsReservedCurrency(match.Groups["category"].Value)) return UnsupportedDraft();

        // Rule 1: exact decimal; comma is only a one/two-digit decimal separator.
        var amount = Unresolved("Enter a positive amount.");
        var number = match.Groups["amount"].Value;
        if (number.Length > 0)
        {
            if (number.Contains(',') && number.Split(',')[1].Length is not (1 or 2)) return UnsupportedDraft();
            try
            {
                var value = DecimalAmount.Parse(number.Replace(',', '.'), "amount");
                if (value <= 0) return UnsupportedDraft();
                amount = Explicit(value.ToString("0.############################", CultureInfo.InvariantCulture));
            }
            catch (DomainValidationException) { return UnsupportedDraft(); }
        }

        // Rule 2: explicit ISO/unambiguous symbol; never resolve $/¥ from home/history.
        var prefix = match.Groups["prefix"].Value; var suffix = match.Groups["suffix"].Value;
        if (prefix.Length > 0 && suffix.Length > 0) return UnsupportedDraft();
        var token = prefix.Length > 0 ? prefix : suffix;
        var currency = Unresolved("Choose the currency using an account.");
        if (token.Length > 0)
        {
            if (token is "$" or "¥") return UnsupportedDraft();
            try
            {
                currency = Explicit(CurrencyCode.Create(token switch
                {
                    "€" => "EUR",
                    "£" => "GBP",
                    "₹" => "INR",
                    "฿" => "THB",
                    _ => token
                }).Value);
            }
            catch (DomainValidationException) { return UnsupportedDraft(); }
        }
        else
        {
            var profile = await profiles.FindAsync(owner, cancellationToken);
            if (profile?.HomeCurrency is { } home)
                currency = new(home.Value, "default", "low", "Home currency default. Verify the account currency.");
        }

        // Rule 3: literal transaction keyword and ISO calendar date only.
        var keyword = match.Groups["type"].Value.ToLowerInvariant();
        var type = keyword.Length == 0 ? Unresolved("Choose income or expense.")
            : Explicit(keyword is "income" or "earned" or "received" or "salary" ? "income" : "expense");
        var date = Unresolved("Choose a calendar date.");
        var dateText = match.Groups["date"].Value;
        if (dateText.Length > 0)
        {
            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) || parsed == default)
                return UnsupportedDraft();
            date = Explicit(dateText);
        }
        var merchantText = match.Groups["merchant"].Value.Trim();
        var merchant = merchantText.Length == 0 ? Unresolved("No merchant supplied.") : Explicit(merchantText);

        // Rule 4: bounded owner-scoped, read-only history. Existing notes provide exact
        // merchant matches; never substring-match notes or infer from another owner.
        var key = OwnerKey.Create(owner.Issuer, owner.Subject);
        var ownedAccounts = (await accounts.ListAsync(owner, false, cancellationToken))
            .Where(a => a.OwnerKey == key && !a.IsArchived).ToArray();
        var ownedCategories = (await categories.ListAsync(owner, null, false, cancellationToken))
            .Where(c => (c.IsSystem || c.OwnerKey == key) && !c.IsArchived).ToArray();
        var matches = merchantText.Length == 0 ? [] : (await history.ListAsync(owner, new(), null, 100, cancellationToken))
            .Where(t => t.OwnerKey == key && !t.IsDeleted && string.Equals(t.Note, merchantText, StringComparison.OrdinalIgnoreCase)
                && t.Currency.Value == currency.Value).ToArray();
        if (type.Value is null && matches.Select(t => t.TransactionType).Distinct().ToArray() is [var historyType])
            type = Suggested(historyType, "history");
        matches = matches.Where(t => t.TransactionType == type.Value).ToArray();

        // Rule 5: exact names or a single eligible suggestion; ambiguity stays unresolved.
        var account = Unresolved("Choose an active account matching the currency.");
        var accountText = match.Groups["account"].Value.Trim();
        var eligibleAccounts = ownedAccounts.Where(a => a.Currency.Value == currency.Value).ToArray();
        if (accountText.Length > 0)
        {
            var named = ownedAccounts.Where(a => string.Equals(a.Name, accountText, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (named is [var explicitAccount] && explicitAccount.Currency.Value != currency.Value) return UnsupportedDraft();
            if (named is [var namedAccount]) account = Explicit(namedAccount.Id.ToString("D"));
        }
        else if (matches.Select(t => t.AccountId).Distinct().Where(id => eligibleAccounts.Any(a => a.Id == id)).ToArray() is [var historyAccount])
            account = Suggested(historyAccount.ToString("D"), "history");
        else if (eligibleAccounts is [var onlyAccount]) account = Suggested(onlyAccount.Id.ToString("D"), "rule");
        var category = Unresolved("Choose an active category for the transaction type.");
        var categoryText = match.Groups["category"].Value.Trim();
        var eligibleCategories = ownedCategories.Where(c => c.Type == type.Value).ToArray();
        if (categoryText.Length > 0)
        {
            if (eligibleCategories.Where(c => string.Equals(c.Name, categoryText, StringComparison.OrdinalIgnoreCase)).ToArray() is [var namedCategory])
                category = Explicit(namedCategory.Id.ToString("D"));
        }
        else if (matches.Select(t => t.CategoryId).Distinct().Where(id => eligibleCategories.Any(c => c.Id == id)).ToArray() is [var historyCategory])
            category = Suggested(historyCategory.ToString("D"), "history");
        cancellationToken.ThrowIfCancellationRequested();
        return new(amount, currency, type, date, account, category, merchant, true, false,
            ["Review every field. Nothing is saved until you confirm."]);
    }

    private static bool ContainsReservedCurrency(string tail)
    {
        foreach (Match token in TailCurrencyTokens.Matches(tail))
        {
            if (token.Value.Length == 1) return true;
            try { _ = CurrencyCode.Create(token.Value); return true; }
            catch (DomainValidationException) { /* Ordinary three-letter name words remain valid. */ }
        }
        return false;
    }

    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromMilliseconds(100));
    private static DraftField<string> Explicit(string value) => new(value, "explicit", "high");
    private static DraftField<string> Suggested(string value, string source) => new(value, source, "medium", ReviewWarning);
    private static DraftField<string> Unresolved(string warning) => new(null, "unresolved", "none", warning);
    private static TransactionDraft UnsupportedDraft()
    {
        var field = Unresolved("Unsupported or ambiguous input. Enter this field manually.");
        return new(field, field, field, field, field, field, field, true, true,
            ["This entry is unsupported or ambiguous. Use the manual form and review every field."]);
    }
}
