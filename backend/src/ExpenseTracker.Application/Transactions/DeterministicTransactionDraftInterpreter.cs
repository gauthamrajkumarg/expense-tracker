using System.Globalization;
using System.Text.RegularExpressions;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Transactions;

public sealed class DeterministicTransactionDraftInterpreter(IFinancialAccountRepository accounts, ICategoryRepository categories,
    ITransactionRepository history, IUserProfileRepository profiles) : ITransactionDraftInterpreter
{
    public const int MaximumTextLength = 500;
    private const string ReviewWarning = "Review this suggestion before saving.";
    private static readonly Regex UnsupportedOperations = Rule(@"\b(transfer|transfers|split|splits|refund|refunds|fee|fees|plus|minus|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|hundred|thousand)\b");
    private static readonly Regex SafeUnsupportedOperation = Rule(
        @"^\s*(?:transfer|transfers|split|splits)\s+(?<amount>[0-9]+(?:[.,][0-9]+)*)\s*(?<currency>[A-Z]{3}|[€£₹฿])\s*$");
    private static readonly Regex TailCurrencyTokens = Rule(@"(?<![\p{L}])[A-Z]{3}(?![\p{L}])|[€£₹฿$¥]");
    // Anchored, intentionally narrow grammar: no extraction from arbitrary prose or OCR.
    private static readonly Regex SingleTransaction = Rule(
        @"^\s*(?:(?<type>expense|spent|paid|income|earned|received|salary)\s*)?" +
        @"(?:(?<prefix>[A-Z]{3}|[€£₹฿$¥])\s*)?(?<amount>[0-9]+(?:[.,][0-9]+)*)?" +
        @"(?:\s*(?<suffix>[A-Z]{3}|[€£₹฿$¥]))?" +
        @"(?:(?:^|\s+)at\s+(?<merchant>[\p{L}][\p{L} .'-]*?))?" +
        @"(?:(?:^|\s+)on\s+(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2}|[0-9]{2}[/.][0-9]{2}[/.][0-9]{4}|today|yesterday))?" +
        @"(?:(?:^|\s+)(?:account:\s*(?<account>[\p{L}][\p{L} .'-]*?)|category:\s*(?<category>[\p{L}][\p{L} .'-]*?))){0,2}\s*$");

    public async Task<TransactionDraft> InterpretAsync(UserIdentity owner, InterpretTransactionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > MaximumTextLength)
            throw new DomainValidationException("text", "Enter between 1 and 500 characters.");
        if (request.Locale is not (null or "en-US" or "en-GB" or "de-DE"))
            throw new DomainValidationException("locale", "Choose a supported Quick Entry locale.");
        if (request.LocalDate == default(DateOnly)) throw new DomainValidationException("localDate", "A valid local calendar date is required.");
        var text = request.Text.Trim();
        if (request.Text.Any(char.IsControl)) return UnsupportedDraft();
        if (UnsupportedOperations.IsMatch(text)) return ParseUnsupportedOperation(text, request.Locale);
        var match = SingleTransaction.Match(text);
        if (!match.Success || match.Groups["account"].Captures.Count > 1 || match.Groups["category"].Captures.Count > 1)
            return UnsupportedDraft();
        // Optional name tails cannot hide another currency or override the amount's
        // currency. Recognize only complete reserved tokens, not name substrings.
        if (ContainsReservedCurrency(match.Groups["merchant"].Value)
            || ContainsReservedCurrency(match.Groups["account"].Value)
            || ContainsReservedCurrency(match.Groups["category"].Value)) return UnsupportedDraft();

        // Rule 1: exact decimal with explicitly selected locale conventions.
        var amount = Unresolved("Enter a positive amount.");
        var number = match.Groups["amount"].Value;
        if (number.Length > 0)
        {
            var invariant = NormalizeAmount(number, request.Locale);
            if (invariant is null) return UnsupportedDraft();
            try
            {
                var value = DecimalAmount.Parse(invariant, "amount");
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

        // Rule 3: relative dates require explicit user-local context; never use server time.
        var keyword = match.Groups["type"].Value.ToLowerInvariant();
        var type = keyword.Length == 0 ? Unresolved("Choose income or expense.")
            : Explicit(keyword is "income" or "earned" or "received" or "salary" ? "income" : "expense");
        var date = Unresolved("Choose a calendar date.");
        var dateText = match.Groups["date"].Value;
        if (dateText.Length > 0)
        {
            if (dateText.Equals("today", StringComparison.OrdinalIgnoreCase) || dateText.Equals("yesterday", StringComparison.OrdinalIgnoreCase))
            {
                if (request.LocalDate is { } local)
                {
                    if (dateText.Equals("yesterday", StringComparison.OrdinalIgnoreCase)) local = local.AddDays(-1);
                    if (local == default) return UnsupportedDraft();
                    date = new(local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "rule", "medium", "Relative date uses your supplied local date. Review before saving.");
                }
                else date = Unresolved("A local date is required for today or yesterday.");
            }
            else
            {
                var formats = request.Locale switch { "en-US" => new[] { "yyyy-MM-dd", "MM/dd/yyyy" }, "en-GB" => ["yyyy-MM-dd", "dd/MM/yyyy"], "de-DE" => ["yyyy-MM-dd", "dd.MM.yyyy"], _ => ["yyyy-MM-dd"] };
                if (!DateOnly.TryParseExact(dateText, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) || parsed == default) return UnsupportedDraft();
                date = Explicit(parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
        }
        var merchantText = match.Groups["merchant"].Value.Trim();
        if (merchantText.Length > 200) return UnsupportedDraft();
        var merchant = merchantText.Length == 0 ? Unresolved("No merchant supplied.") : Explicit(merchantText);

        // Rule 4: bounded owner-scoped exact normalized merchant history, never notes.
        var key = OwnerKey.Create(owner.Issuer, owner.Subject);
        var ownedAccounts = (await accounts.ListAsync(owner, false, cancellationToken))
            .Where(a => a.OwnerKey == key && !a.IsArchived).ToArray();
        var ownedCategories = (await categories.ListAsync(owner, null, false, cancellationToken))
            .Where(c => (c.IsSystem || c.OwnerKey == key) && !c.IsArchived).ToArray();
        var accountText = match.Groups["account"].Value.Trim();
        var namedAccounts = ownedAccounts.Where(a => string.Equals(a.Name, accountText, StringComparison.OrdinalIgnoreCase)).ToArray();
        var preferred = ownedAccounts.SingleOrDefault(a => a.Id == request.PreferredAccountId);
        if (token.Length == 0 && (namedAccounts is [var namedContext] ? namedContext : preferred) is { } contextAccount)
            currency = new(contextAccount.Currency.Value, "default", "low", "Account currency default. Review before saving.");
        var merchantKey = TransactionText.Normalize(merchantText);
        var matches = merchantKey is null ? [] : (await history.ListAsync(owner, new(NormalizedMerchant: merchantKey), null, 100, cancellationToken))
            .Where(t => t.OwnerKey == key && !t.IsDeleted && t.NormalizedMerchant == merchantKey
                && t.Currency.Value == currency.Value).ToArray();
        if (type.Value is null && matches.Select(t => t.TransactionType).Distinct().ToArray() is [var historyType])
            type = Suggested(historyType, "history");
        matches = matches.Where(t => t.TransactionType == type.Value).ToArray();

        // Rule 5: exact names or a single eligible suggestion; ambiguity stays unresolved.
        var account = Unresolved("Choose an active account matching the currency.");
        var eligibleAccounts = ownedAccounts.Where(a => a.Currency.Value == currency.Value).ToArray();
        if (accountText.Length > 0)
        {
            var named = namedAccounts;
            if (named is [var explicitAccount] && explicitAccount.Currency.Value != currency.Value) return UnsupportedDraft();
            if (named is [var namedAccount]) account = Explicit(namedAccount.Id.ToString("D"));
        }
        else if (request.PreferredAccountId is not null)
        {
            if (preferred is not null && preferred.Currency.Value == currency.Value)
                account = new(preferred.Id.ToString("D"), "default", "low", "Preferred account default. Review before saving.");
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
        else if (matches.Length == 0)
        {
            var categoryName = keyword == "salary" ? "Salary" : Rule(@"\b(coffee|breakfast|lunch|dinner|groceries)\b").IsMatch(merchantText) ? "Food" : null;
            if (categoryName is not null && eligibleCategories.Where(c => c.Name == categoryName).ToArray() is [var candidate])
                category = Suggested(candidate.Id.ToString("D"), "rule");
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new(amount, currency, type, date, account, category, merchant, true, false,
            ["Review every field. Nothing is saved until you confirm."]);
    }

    private static string? NormalizeAmount(string number, string? locale)
    {
        if (locale is null)
            return Rule(@"^[0-9]+(?:\.[0-9]+|,[0-9]{1,2})?$").IsMatch(number) ? number.Replace(',', '.') : null;
        var german = locale == "de-DE";
        var pattern = german ? @"^(?:[0-9]+|[1-9][0-9]{0,2}(?:\.[0-9]{3})+)(?:,[0-9]+)?$" : @"^(?:[0-9]+|[1-9][0-9]{0,2}(?:,[0-9]{3})+)(?:\.[0-9]+)?$";
        if (!Rule(pattern).IsMatch(number)) return null;
        return german ? number.Replace(".", "", StringComparison.Ordinal).Replace(',', '.') : number.Replace(",", "", StringComparison.Ordinal);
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
    private static TransactionDraft ParseUnsupportedOperation(string text, string? locale)
    {
        var match = SafeUnsupportedOperation.Match(text);
        if (!match.Success) return UnsupportedDraft();
        var normalized = NormalizeAmount(match.Groups["amount"].Value, locale);
        if (normalized is null) return UnsupportedDraft();
        try
        {
            var value = DecimalAmount.Parse(normalized, "amount");
            if (value <= 0) return UnsupportedDraft();
            var amount = Explicit(value.ToString("0.############################", CultureInfo.InvariantCulture));
            var token = match.Groups["currency"].Value;
            var currency = Explicit(CurrencyCode.Create(token switch
            {
                "€" => "EUR",
                "£" => "GBP",
                "₹" => "INR",
                "฿" => "THB",
                _ => token
            }).Value);
            return UnsupportedDraft(amount, currency);
        }
        catch (DomainValidationException) { return UnsupportedDraft(); }
    }

    private static TransactionDraft UnsupportedDraft(DraftField<string>? amount = null, DraftField<string>? currency = null)
    {
        var field = Unresolved("Unsupported or ambiguous input. Enter this field manually.");
        var warning = amount is null && currency is null
            ? "This entry is unsupported or ambiguous. Use the manual form and review every field."
            : "This operation is unsupported. Review the recognized amount and currency, then complete the manual form.";
        return new(amount ?? field, currency ?? field, field, field, field, field, field, true, true,
            [warning]);
    }
}
