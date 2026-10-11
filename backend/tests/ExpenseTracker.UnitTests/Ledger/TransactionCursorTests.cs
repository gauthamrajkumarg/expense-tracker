using ExpenseTracker.Application.Transactions;
using System.Globalization;
using ExpenseTracker.Domain.Common;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class TransactionCursorTests
{
    [Fact]
    public void Cursor_roundtrips_only_calendar_date_and_id_with_url_safe_canonical_encoding()
    {
        var cursor = new TransactionCursor(new DateOnly(2026, 10, 6), Guid.Parse("00000000-0000-0000-0000-00000000000f"));
        var encoded = cursor.Encode();
        Assert.Matches("^[A-Za-z0-9_-]+$", encoded);
        Assert.Equal(cursor, TransactionCursor.Decode(encoded));
        Assert.True(cursor.IsAfter(new DateOnly(2026, 10, 5), Guid.NewGuid()));
        Assert.True(cursor.IsAfter(new DateOnly(2026, 10, 6), Guid.Parse("00000000-0000-0000-0000-00000000000e")));
        Assert.False(cursor.IsAfter(new DateOnly(2026, 10, 6), cursor.Id));
        Assert.False(cursor.IsAfter(new DateOnly(2026, 10, 7), Guid.NewGuid()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-cursor")]
    [InlineData("!!!!")]
    [InlineData("e30")]
    [InlineData("ZGF0ZQ==")]
    public void Malformed_cursor_is_safe_field_validation(string encoded) =>
        Assert.Equal("cursor", Assert.Throws<DomainValidationException>(() => TransactionCursor.Decode(encoded)).Field);

    [Fact]
    public void Oversized_cursor_is_rejected_before_decoding() =>
        Assert.Throws<DomainValidationException>(() => TransactionCursor.Decode(new string('A', 4096)));

    [Fact]
    public void Cursor_order_keys_are_independent_of_server_calendar_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            var cursor = new TransactionCursor(new(2026, 10, 6), Guid.Parse("00000000-0000-0000-0000-000000000001"));
            Assert.Equal(new DateOnly(2026, 10, 6), TransactionCursor.Decode(cursor.Encode()).OccurredOn);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }
}
