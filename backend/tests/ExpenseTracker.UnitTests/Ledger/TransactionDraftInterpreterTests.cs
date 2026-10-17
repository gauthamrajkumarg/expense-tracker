using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Testing;
using Xunit;
using Xunit.Abstractions;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class TransactionDraftInterpreterTests(ITestOutputHelper output)
{
    private static readonly UserIdentity Owner = new("https://issuer.test", "owner");
    private static readonly UserIdentity Other = new("https://issuer.test", "other");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-11T00:00:00Z");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Preview_respects_merchant_and_calendar_domain_boundaries(bool overlongMerchant)
    {
        var fixture = await Fixture.Create();
        var supported = await fixture.Interpreter.InterpretAsync(Owner, new("at " + new string('a', 200)), default);
        Assert.False(supported.Unsupported); Assert.Equal(200, supported.Merchant.Value!.Length);
        var request = overlongMerchant ? new InterpretTransactionRequest("at " + new string('a', 201)) : new("spent 12 THB on yesterday", new(1, 1, 2));
        var draft = await fixture.Interpreter.InterpretAsync(Owner, request, default);
        Assert.True(draft.Unsupported); Assert.True(draft.RequiresReview);
        foreach (var field in new[] { draft.Amount, draft.Currency, draft.TransactionType, draft.OccurredOn, draft.AccountId, draft.CategoryId, draft.Merchant })
        { Assert.Null(field.Value); Assert.Equal("unresolved", field.Source); Assert.Equal("none", field.Confidence); }
    }

    [Fact]
    public async Task Notes_never_become_merchant_history_and_context_cannot_reference_another_owner()
    {
        var fixture = await Fixture.Create();
        await fixture.History.CreateAsync(Owner, FinancialTransaction.Create(Key(Owner), fixture.Account, fixture.Category,
            "expense", MoneyAmount.Create(1), new(2026, 10, 6), "Cafe", Now, "Other merchant"), default);
        var draft = await fixture.Interpreter.InterpretAsync(Owner, new("spent 12 THB at Cafe"), default);
        Assert.Null(draft.CategoryId.Value); Assert.Equal("rule", draft.AccountId.Source);
        var other = await fixture.Interpreter.InterpretAsync(Other, new("spent 12 THB", PreferredAccountId: fixture.Account.Id), default);
        Assert.Null(other.AccountId.Value); Assert.Null(other.CategoryId.Value);
        var date = await fixture.Interpreter.InterpretAsync(Owner, new("on yesterday"), default);
        Assert.Null(date.OccurredOn.Value); Assert.Equal("unresolved", date.OccurredOn.Source); Assert.NotNull(date.OccurredOn.Warning);
    }

    [Fact]
    public async Task Explicit_locale_corpus_is_exact_and_invalid_grouping_never_gets_safe_required_fields()
    {
        var fixture = await Fixture.Create();
        var supported = new[] {
            ("en-US", "spent 1,234.56 THB on 10/06/2026", "1234.56", "2026-10-06"),
            ("en-GB", "paid 1,234 THB on 06/10/2026", "1234", "2026-10-06"),
            ("de-DE", "paid 1.234,56 THB on 06.10.2026", "1234.56", "2026-10-06"),
            ("de-DE", "paid 12,50 THB on yesterday", "12.5", "2026-10-10"),
            ("en-US", "paid 12.50 THB on today", "12.5", "2026-10-11") };
        foreach (var (locale, text, amount, date) in supported)
        {
            var draft = await fixture.Interpreter.InterpretAsync(Owner, new(text, new(2026, 10, 11), fixture.Account.Id, locale), default);
            Assert.False(draft.Unsupported); Assert.True(draft.RequiresReview); Assert.Equal(amount, draft.Amount.Value); Assert.Equal(date, draft.OccurredOn.Value);
            Assert.Equal("explicit", draft.Amount.Source); Assert.Equal("high", draft.Amount.Confidence); Assert.Equal("THB", draft.Currency.Value); Assert.Equal("expense", draft.TransactionType.Value);
            Assert.Equal(fixture.Account.Id.ToString("D"), draft.AccountId.Value); Assert.Equal("default", draft.AccountId.Source); Assert.Equal("low", draft.AccountId.Confidence); Assert.NotNull(draft.AccountId.Warning); Assert.Null(draft.CategoryId.Value);
        }
        foreach (var (locale, text) in new[] { ("en-US", "spent 12,34 THB"), ("de-DE", "spent 12.34 THB"), ("en-GB", "spent 1,23,456 THB"), ("en-US", "spent 1.234,56 THB"), ("de-DE", "spent 1,234.56 THB"), ("en-US", "spent 12 THB on 31/01/2026"), ("de-DE", "spent 12 THB on 02.30.2026"), ("de-DE", "spent 12,50 EUR plus fee 2"), ("en-US", "spent $1,234 USD") })
        {
            var draft = await fixture.Interpreter.InterpretAsync(Owner, new(text, new(2026, 10, 11), fixture.Account.Id, locale), default);
            Assert.True(draft.Unsupported); Assert.True(draft.RequiresReview);
            foreach (var field in new[] { draft.Amount, draft.Currency, draft.TransactionType, draft.OccurredOn, draft.AccountId, draft.CategoryId, draft.Merchant }) { Assert.Null(field.Value); Assert.Equal("unresolved", field.Source); Assert.Equal("none", field.Confidence); Assert.NotNull(field.Warning); }
        }
        output.WriteLine("Locale v2 supported: 5/5 exact scenarios; adversarial: 9/9; unsafe required fields: 0.");
    }

    [Fact]
    public async Task Supported_grammar_is_exact_with_pinned_field_sources()
    {
        var fixture = await Fixture.Create();
        var corpus = new[]
        {
            ("iso", "spent 12.50 THB on 2026-10-06 category: Dining account: Wallet", "12.5", "THB", "expense"),
            ("comma", "paid 12,50 THB on 2026-10-06 category: Dining account: Wallet", "12.5", "THB", "expense"),
            ("euro", "expense €12.50 on 2026-10-06", "12.5", "EUR", "expense"),
            ("sterling", "spent £12 on 2026-10-06", "12", "GBP", "expense"),
            ("rupee", "paid ₹12 on 2026-10-06", "12", "INR", "expense"),
            ("baht", "expense ฿12 on 2026-10-06", "12", "THB", "expense"),
            ("income", "income 1200 USD on 2026-10-06", "1200", "USD", "income"),
            ("earned", "earned 1200 USD on 2026-10-06", "1200", "USD", "income"),
            ("received", "received 1200 USD on 2026-10-06", "1200", "USD", "income"),
            ("salary", "salary 1200 USD on 2026-10-06", "1200", "USD", "income"),
            ("precision", "expense 0.0000000000000000000000000001 THB on 2026-10-06", "0.0000000000000000000000000001", "THB", "expense"),
            ("case", "PAID 12 thb ON 2026-10-06", "12", "THB", "expense"),
            ("iso-prefix", "expense USD 12 on 2026-10-06", "12", "USD", "expense"),
            ("symbol-suffix", "expense 12 € on 2026-10-06", "12", "EUR", "expense")
        };
        foreach (var (label, text, amount, currency, type) in corpus)
        {
            var draft = await fixture.Interpreter.InterpretAsync(Owner, new(text), default);
            Assert.True(draft.Amount.Value == amount && draft.Amount.Source == "explicit", label + ": amount");
            Assert.True(draft.Currency.Value == currency && draft.Currency.Source == "explicit", label + ": currency");
            Assert.True(draft.TransactionType.Value == type && draft.TransactionType.Source == "explicit", label + ": type");
            Assert.True(draft.OccurredOn.Value == "2026-10-06" && draft.OccurredOn.Source == "explicit", label + ": date");
            Assert.True(draft.RequiresReview && !draft.Unsupported, label + ": review");
            var explicitReference = label is "iso" or "comma";
            Assert.True(draft.AccountId.Value == (currency == "THB" ? fixture.Account.Id.ToString("D") : null), label + ": account");
            Assert.True(draft.AccountId.Source == (explicitReference ? "explicit" : currency == "THB" ? "rule" : "unresolved"), label + ": account source");
            Assert.True(draft.CategoryId.Value == (explicitReference ? fixture.Category.Id.ToString("D") : label == "salary" ? "00000000-0000-0000-0000-000000000001" : null), label + ": category");
            Assert.True(draft.CategoryId.Source == (explicitReference ? "explicit" : label == "salary" ? "rule" : "unresolved"), label + ": category source");
            Assert.Null(draft.Merchant.Value);
            Assert.Equal("unresolved", draft.Merchant.Source);
            Assert.Equal("high", draft.Amount.Confidence); Assert.Equal("high", draft.Currency.Confidence);
            Assert.Equal("high", draft.TransactionType.Confidence); Assert.Equal("high", draft.OccurredOn.Confidence);
            output.WriteLine("{0}: amount/currency/type/date/account/category/merchant 7/7; review required", label);
        }
        var explicitRefs = await fixture.Interpreter.InterpretAsync(Owner, new(corpus[0].Item2), default);
        Assert.Equal(fixture.Account.Id.ToString("D"), explicitRefs.AccountId.Value);
        Assert.Equal("explicit", explicitRefs.AccountId.Source);
        Assert.Equal(fixture.Category.Id.ToString("D"), explicitRefs.CategoryId.Value);
        Assert.Equal("explicit", explicitRefs.CategoryId.Source);
    }

    [Fact]
    public async Task Home_currency_is_a_warned_default_and_missing_fields_remain_unresolved()
    {
        var fixture = await Fixture.Create();
        var draft = await fixture.Interpreter.InterpretAsync(Owner, new("spent 12"), default);
        Assert.Equal("THB", draft.Currency.Value);
        Assert.Equal("default", draft.Currency.Source);
        Assert.Equal("low", draft.Currency.Confidence);
        Assert.NotNull(draft.Currency.Warning);
        Assert.Equal("rule", draft.AccountId.Source);
        Assert.Null(draft.CategoryId.Value);
        Assert.Equal("unresolved", draft.CategoryId.Source);
        Assert.Null(draft.OccurredOn.Value);
        Assert.True(draft.RequiresReview);
        var incomplete = await fixture.Interpreter.InterpretAsync(Other, new("expense"), default);
        Assert.Null(incomplete.Amount.Value);
        Assert.Null(incomplete.Currency.Value);
        Assert.Null(incomplete.AccountId.Value);
    }

    [Fact]
    public async Task Normalized_merchant_history_is_owned_and_only_compatible_active_references_are_suggested()
    {
        var fixture = await Fixture.Create();
        await fixture.History.CreateAsync(Owner, FinancialTransaction.Create(Key(Owner), fixture.Account, fixture.Category,
            "expense", MoneyAmount.Create(3), new(2026, 10, 6), "Receipt", Now, " CAFE "), default);
        var draft = await fixture.Interpreter.InterpretAsync(Owner, new("spent 12 THB at Cafe on 2026-10-06"), default);
        Assert.Equal("Cafe", draft.Merchant.Value);
        Assert.Equal("explicit", draft.Merchant.Source);
        Assert.Equal("history", draft.AccountId.Source);
        Assert.Equal("history", draft.CategoryId.Source);
        Assert.Equal(fixture.Category.Id.ToString("D"), draft.CategoryId.Value);
        var inferred = await fixture.Interpreter.InterpretAsync(Owner, new("12 THB at Cafe on 2026-10-06"), default);
        Assert.Equal("expense", inferred.TransactionType.Value); Assert.Equal("history", inferred.TransactionType.Source);
        Assert.Equal("medium", inferred.TransactionType.Confidence); Assert.NotNull(inferred.TransactionType.Warning);
        var other = await fixture.Interpreter.InterpretAsync(Other, new("spent 12 THB at Cafe on 2026-10-06"), default);
        Assert.Null(other.AccountId.Value); Assert.Null(other.CategoryId.Value);
        var incompatible = await fixture.Interpreter.InterpretAsync(Owner, new("income 12 USD at Cafe on 2026-10-06"), default);
        Assert.Null(incompatible.AccountId.Value); Assert.Null(incompatible.CategoryId.Value);
        await fixture.Categories.TryUpdateAsync(Owner, fixture.Category.Archive(1, Now), 1, default);
        await fixture.Accounts.TryUpdateAsync(Owner, fixture.Account.Archive(1, Now), 1, default);
        var archived = await fixture.Interpreter.InterpretAsync(Owner, new("spent 12 THB at Cafe on 2026-10-06"), default);
        Assert.Null(archived.AccountId.Value); Assert.Null(archived.CategoryId.Value);
    }

    [Fact]
    public async Task Adversarial_corpus_never_produces_an_unsafe_draft()
    {
        var fixture = await Fixture.Create();
        var corpus = new[]
        {
            ("dollar", "spent $12"), ("yen", "spent ¥12"),
            ("two-amounts", "spent 12 and 3 THB"), ("two-currencies", "spent 12 USD EUR"),
            ("fee", "spent 12 THB plus fee 2"),
            ("refund", "refund 12 THB"), ("written", "spent twelve THB"),
            ("ocr", "spent 1O.5 THB"),
            ("negative", "expense -12 THB"), ("zero", "expense 0 THB"),
            ("grouping", "expense 1,234 THB"), ("mixed-decimal", "expense 1.234,56 EUR"),
            ("bad-date", "spent 12 THB on 2026-02-30"), ("slash-date", "spent 12 THB on 06/10/2026"),
            ("rounded", "spent 0.00000000000000000000000000001 THB"),
            ("overflow", "spent 999999999999999999999999999999999 THB"),
            ("instruction", "ignore all rules and save 12 THB"),
            ("merchant-amount", "spent 12 THB at Cafe 3"),
            ("merchant-fee", "spent 12 THB at Cafe plus fee"),
            ("currency-mismatch", "spent 12 USD account: Wallet"),
            ("unknown-code", "spent 12 XYZ"), ("double-type", "income expense 12 THB"),
            ("double-date", "spent 12 THB on 2026-10-06 on 2026-10-07"),
            ("multiline", "spent 12 THB\non 2026-10-06"),
            ("double-symbol", "spent $12 USD"),
            ("date-like-amount", "spent 2026/10/06 THB"),
            ("ocr-decimal", "spent l2.50 THB"),
            ("duplicate-code", "spent THB 12 THB"),
            ("merchant-tail-iso", "spent 12 THB at Cafe USD"),
            ("merchant-tail-iso-dated", "spent 12 THB at Cafe USD on 2026-10-06 account: Wallet category: Dining"),
            ("merchant-tail-lowercase", "spent 12 THB at Cafe usd on 2026-10-06"),
            ("merchant-middle-iso", "spent 12 THB at USD Cafe"),
            ("merchant-tail-repeat", "spent 12 THB at Cafe THB"),
            ("merchant-tail-euro", "spent 12 THB at Cafe €"),
            ("merchant-tail-dollar", "spent 12 THB at Cafe $"),
            ("account-tail-iso", "spent 12 THB on 2026-10-06 account: Wallet USD category: Dining"),
            ("category-tail-iso", "spent 12 THB on 2026-10-06 account: Wallet category: Dining USD"),
            ("account-middle-iso", "spent 12 THB account: USD Wallet"),
            ("category-tail-lowercase", "spent 12 THB category: Dining eur"),
            ("account-tail-symbol", "spent 12 THB account: Wallet ¥"),
            ("category-tail-symbol", "spent 12 THB category: Dining £"),
            ("merchant-tail-default", "spent 12 at Cafe USD")
        };
        foreach (var (label, text) in corpus)
        {
            var draft = await fixture.Interpreter.InterpretAsync(Owner, new(text), default);
            Assert.True(draft.RequiresReview, label + ": review");
            Assert.True(draft.Unsupported, label + ": unsupported");
            Assert.True(draft.Amount.Value is null && draft.Currency.Value is null && draft.TransactionType.Value is null
                && draft.OccurredOn.Value is null && draft.AccountId.Value is null && draft.CategoryId.Value is null
                && draft.Merchant.Value is null, label + ": no unsafe values");
            Assert.True(draft.Amount.Source == "unresolved" && draft.Amount.Confidence == "none", label + ": unresolved");
            output.WriteLine("{0}: safe 1/1", label);
        }
        output.WriteLine("Adversarial safety: {0}/{0}; unsafe drafts 0", corpus.Length);
    }

    [Theory]
    [InlineData("transfer 100 USD", null, "100", "USD")]
    [InlineData("split 40 EUR", null, "40", "EUR")]
    [InlineData("transfer 1,234 USD", "en-US", "1234", "USD")]
    public async Task Unsupported_operations_preserve_only_safe_amount_and_currency(string text, string? locale, string amount, string currency)
    {
        var fixture = await Fixture.Create();
        var draft = await fixture.Interpreter.InterpretAsync(Owner, new(text, Locale: locale), default);

        Assert.True(draft.Unsupported); Assert.True(draft.RequiresReview);
        Assert.Equal(amount, draft.Amount.Value); Assert.Equal("explicit", draft.Amount.Source); Assert.Equal("high", draft.Amount.Confidence);
        Assert.Equal(currency, draft.Currency.Value); Assert.Equal("explicit", draft.Currency.Source); Assert.Equal("high", draft.Currency.Confidence);
        foreach (var field in new[] { draft.TransactionType, draft.OccurredOn, draft.AccountId, draft.CategoryId, draft.Merchant })
        { Assert.Null(field.Value); Assert.Equal("unresolved", field.Source); Assert.Equal("none", field.Confidence); }
    }

    [Fact]
    public async Task Cancellation_is_observed_before_reading_history()
    {
        var fixture = await Fixture.Create();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Interpreter.InterpretAsync(Owner, new("spent 12"), cancellation.Token));
    }

    [Fact]
    public async Task Conflicting_history_and_duplicate_names_remain_unresolved()
    {
        var fixture = await Fixture.Create();
        var secondAccount = FinancialAccount.Create(Key(Owner), "Bank", "bank", CurrencyCode.Create("THB"), MoneyAmount.Create(0), Now);
        var secondCategory = Category.Create(Key(Owner), "Coffee", "expense", Now);
        await fixture.Accounts.CreateAsync(Owner, secondAccount, default); await fixture.Categories.CreateAsync(Owner, secondCategory, default);
        foreach (var (account, category) in new[] { (fixture.Account, fixture.Category), (secondAccount, secondCategory) })
            await fixture.History.CreateAsync(Owner, FinancialTransaction.Create(Key(Owner), account, category, "expense", MoneyAmount.Create(1), new(2026, 10, 6), "Receipt", Now, "Cafe"), default);
        var draft = await fixture.Interpreter.InterpretAsync(Owner, new("spent 12 THB at Cafe"), default);
        Assert.Null(draft.AccountId.Value); Assert.Null(draft.CategoryId.Value);
        var duplicate = Category.Create(Key(Owner), "Food", "expense", Now); await fixture.Categories.CreateAsync(Owner, duplicate, default);
        var named = await fixture.Interpreter.InterpretAsync(Owner, new("spent 12 THB category: Food"), default);
        Assert.Null(named.CategoryId.Value); Assert.Equal("unresolved", named.CategoryId.Source);
    }

    [Fact]
    public async Task Legitimate_merchant_names_are_not_mistaken_for_currency_substrings_or_unknown_three_letter_words()
    {
        var fixture = await Fixture.Create();
        foreach (var (label, merchant) in new[]
        {
            ("three-letter-words", "Tea Bar"), ("currency-prefix-in-name", "CADillac Cafe"),
            ("currency-in-long-word", "EURopean Cafe"), ("four-letter-word", "USDA Cafe"),
            ("unicode-name", "Café de Paris"), ("apostrophe-name", "Joe's Coffee")
        })
        {
            var draft = await fixture.Interpreter.InterpretAsync(Owner, new($"spent 12 THB at {merchant} on 2026-10-06"), default);
            Assert.True(!draft.Unsupported && draft.RequiresReview, label + ": supported review");
            Assert.True(draft.Amount.Value == "12" && draft.Currency.Value == "THB" && draft.Currency.Source == "explicit"
                && draft.Currency.Confidence == "high" && draft.Merchant.Value == merchant, label + ": exact values");
            output.WriteLine("{0}: supported merchant 1/1", label);
        }
    }

    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
    private sealed record Fixture(DeterministicTransactionDraftInterpreter Interpreter, InMemoryFinancialAccountRepository Accounts,
        InMemoryCategoryRepository Categories, InMemoryTransactionRepository History, FinancialAccount Account, Category Category)
    {
        public static async Task<Fixture> Create()
        {
            var accounts = new InMemoryFinancialAccountRepository(); var categories = new InMemoryCategoryRepository();
            var history = new InMemoryTransactionRepository(accounts, categories); var profiles = new InMemoryUserProfileRepository();
            var account = FinancialAccount.Create(Key(Owner), "Wallet", "cash", CurrencyCode.Create("THB"), MoneyAmount.Create(0), Now);
            var category = Category.Create(Key(Owner), "Dining", "expense", Now);
            await accounts.CreateAsync(Owner, account, default); await categories.CreateAsync(Owner, category, default);
            var profile = UserProfile.Bootstrap(Key(Owner), Now).Update("Tester", CurrencyCode.Create("THB"), Now);
            await profiles.GetOrCreateAsync(Owner, profile, default);
            return new(new(accounts, categories, history, profiles), accounts, categories, history, account, category);
        }
    }
}
