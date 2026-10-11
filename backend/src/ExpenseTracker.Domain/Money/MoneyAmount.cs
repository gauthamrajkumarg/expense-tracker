namespace ExpenseTracker.Domain.Money;

public sealed record MoneyAmount
{
    private MoneyAmount(decimal value) => Value = value;

    public decimal Value { get; }

    public static MoneyAmount Create(decimal value) => new(value);
}
