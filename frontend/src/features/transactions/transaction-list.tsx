import type { Account, Category } from "@/features/onboarding/adapter";
import { Button } from "@/components/ui/button";
import { FinancialAmount } from "@/components/ui/financial-amount";
import { NormalizationStatus } from "./normalization-status";
import type { Transaction } from "./types";
export function TransactionList({
  transactions,
  accounts,
  categories,
  homeCurrency,
  onEdit,
  onDelete,
  onClassify,
}: {
  transactions: Transaction[];
  accounts: Account[];
  categories: Category[];
  homeCurrency?: string;
  onEdit: (transaction: Transaction, trigger: HTMLButtonElement) => void;
  onDelete: (transaction: Transaction, trigger: HTMLButtonElement) => void;
  onClassify: (transaction: Transaction, trigger: HTMLButtonElement) => void;
}) {
  const accountName = (transaction: Transaction) =>
    accounts.find((account) => account.id === transaction.accountId)?.name ??
    "Unavailable account";
  const categoryName = (transaction: Transaction) =>
    categories.find((category) => category.id === transaction.categoryId)
      ?.name ?? "Unavailable category";
  const direction = (transaction: Transaction) =>
    transaction.transactionType === "income" ? "income" : "expense";
  const amount = (transaction: Transaction) => (
    <FinancialAmount
      amount={transaction.amount}
      currency={transaction.currency}
      direction={direction(transaction)}
      className="break-all"
    />
  );
  const actions = (transaction: Transaction) => (
    <div className="flex flex-wrap gap-1">
      <Button
        variant="ghost"
        onClick={(event) => onClassify(transaction, event.currentTarget)}
        aria-label={`Classify ${categoryName(transaction)} on ${transaction.occurredOn}`}
      >
        Classify
      </Button>
      <Button
        variant="ghost"
        onClick={(event) => onEdit(transaction, event.currentTarget)}
        aria-label={`Edit ${categoryName(transaction)} on ${transaction.occurredOn}`}
      >
        Edit
      </Button>
      <Button
        variant="ghost"
        onClick={(event) => onDelete(transaction, event.currentTarget)}
        aria-label={`Delete ${categoryName(transaction)} on ${transaction.occurredOn}`}
      >
        Delete
      </Button>
    </div>
  );
  if (!transactions.length)
    return (
      <div className="bg-card rounded-2xl border p-6">
        <p className="font-bold">No transactions here yet.</p>
        <p className="text-muted-foreground mt-2">
          Add a transaction or change your filters to see more of your ledger.
        </p>
      </div>
    );
  return (
    <>
      <table className="transaction-table w-full table-fixed border-collapse text-left">
        <caption className="sr-only">Transaction history</caption>
        <thead>
          <tr>
            {["Date", "Details", "Original", "Normalized", "Actions"].map(
              (label) => (
                <th scope="col" key={label} className="border-b p-3">
                  {label}
                </th>
              ),
            )}
          </tr>
        </thead>
        <tbody>
          {transactions.map((transaction) => (
            <tr key={transaction.id} className="align-top">
              <td className="border-b p-3">
                <time dateTime={transaction.occurredOn}>
                  {transaction.occurredOn}
                </time>
              </td>
              <th scope="row" className="border-b p-3 font-normal">
                <p className="font-bold">{categoryName(transaction)}</p>
                <p>{accountName(transaction)}</p>
                <p className="text-muted-foreground text-sm">
                  {direction(transaction) === "income" ? "Income" : "Expense"}
                </p>
                {(transaction.isTaxDeductible ||
                  transaction.isReimbursable) && (
                  <p className="mt-2 text-sm">
                    {transaction.isTaxDeductible && "Personal tax marker"}
                    {transaction.isTaxDeductible &&
                      transaction.isReimbursable &&
                      " · "}
                    {transaction.isReimbursable &&
                      "Personal reimbursable marker"}
                  </p>
                )}
                {transaction.merchant && (
                  <p className="mt-2">Merchant: {transaction.merchant}</p>
                )}
                {transaction.note && <p className="mt-2">{transaction.note}</p>}
              </th>
              <td className="border-b p-3">{amount(transaction)}</td>
              <td className="border-b p-3">
                <NormalizationStatus
                  transaction={transaction}
                  homeCurrency={homeCurrency}
                  showOriginal={false}
                />
              </td>
              <td className="border-b p-3">{actions(transaction)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <ul
        aria-label="Transaction cards"
        className="transaction-cards min-w-0 space-y-4"
      >
        {transactions.map((transaction) => (
          <li
            key={transaction.id}
            className="bg-card min-w-0 space-y-3 rounded-2xl border p-4"
          >
            <div className="flex flex-wrap justify-between gap-2">
              <p className="font-bold">{categoryName(transaction)}</p>
              <time dateTime={transaction.occurredOn}>
                {transaction.occurredOn}
              </time>
            </div>
            <dl>
              <div>
                <dt className="text-muted-foreground text-sm">Account</dt>
                <dd>{accountName(transaction)}</dd>
              </div>
              <div className="mt-2">
                <dt className="sr-only">Amounts and normalization</dt>
                <dd>
                  <NormalizationStatus
                    transaction={transaction}
                    homeCurrency={homeCurrency}
                  />
                </dd>
              </div>
              {transaction.merchant && (
                <div className="mt-2">
                  <dt className="text-muted-foreground text-sm">Merchant</dt>
                  <dd>{transaction.merchant}</dd>
                </div>
              )}
              {transaction.note && (
                <div className="mt-2">
                  <dt className="text-muted-foreground text-sm">Note</dt>
                  <dd>{transaction.note}</dd>
                </div>
              )}
            </dl>
            {actions(transaction)}
          </li>
        ))}
      </ul>
    </>
  );
}
