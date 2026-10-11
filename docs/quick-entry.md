# Deterministic Quick Entry

Quick Entry prepares a draft; it does not create a transaction. Every draft requires review. The editable preview uses the ordinary transaction form, and only **Confirm and save transaction** invokes the ordinary create endpoint. Escape/Close retains the original text. Add transaction remains the manual fallback. Alt+Q focuses Quick Entry when an editor is not already open.

## Supported grammar

One line, at most 500 characters, in this order:

```text
[type] [currency] amount [currency] [at merchant] [on YYYY-MM-DD] [account: name] [category: name]
```

- Expense keywords: `expense`, `spent`, `paid`. Income keywords: `income`, `earned`, `received`, `salary`. Keywords and ISO codes are case insensitive.
- One positive, exactly representable .NET decimal amount. A dot is a decimal separator with up to 28 fractional digits when exactly representable. A comma is a decimal separator only with one or two fractional digits; grouping separators are unsupported. Transport amounts remain invariant decimal strings.
- One supported ISO currency code, before or after the amount, or the unambiguous symbols `€`, `£`, `₹`, `฿`. `$` and `¥` are always unsupported, including when another currency is also present.
- Dates must be explicit valid ISO calendar dates. Missing dates stay blank. No relative-date, local-time, or timezone guess is made.
- Merchant and reference names start with a Unicode letter and contain only letters, spaces, dots, apostrophes or hyphens. Digit-containing names require manual entry. The merchant is editable through the ordinary Note field.
- Complete reserved ISO currency tokens or currency symbols in merchant/account/category tails are ambiguous and require manual entry, even if the amount already has a currency. Currency substrings inside longer names and ordinary non-currency three-letter words remain valid names.
- Account/category clauses may appear in either order, once each. Names must match exactly, ignoring case, and identify a single eligible reference. Duplicate names stay unresolved.
- The keyword, amount, currency, date and reference clauses can be missing: a partial draft requires the missing fields to be completed manually. Unknown remaining prose is unsupported.

Examples with synthetic values:

```text
spent 12,50 THB at Cafe on 2026-10-06
income USD 1200 on 2026-10-06
expense €12.50 on 2026-10-06
paid 12 THB on 2026-10-06 account: Wallet category: Dining
```

Unsupported transfers, splits, refunds, fees, written numbers, multiple amounts/currencies/dates, zero/negative amounts, excess precision, OCR-like mistakes, multiline/control characters and unknown prose return a draft with unresolved fields and an unsupported message. There is no extraction from arbitrary prose. Conservative false negatives are intentional.

## Suggestions and safety

Sources are `explicit`, `history`, `rule`, `default`, or `unresolved`; confidence labels are `high`, `medium`, `low`, or `none`. These are deterministic provenance/uncertainty labels, not calibrated probability estimates. They never authorize saving. `RequiresReview` is always true.

An omitted currency can use the authenticated owner's configured home currency, marked `default`/`low` with a warning. Exact merchant matches use existing transaction notes among the owner's most recent 100 non-deleted transactions, respecting currency and type. No merchant training store or new persistence is added. Conflicting histories stay unresolved. Account suggestions require an active owned account of the resolved currency. Category suggestions require an active owned or system category of the resolved type. A single eligible account can be suggested by rule. There is no arbitrary category default. Choosing another account in review explicitly corrects the draft currency before normal server validation.

`POST /api/transactions/interpret` requires authentication, has its own per-owner limit of 20 requests/minute without queuing, forwards request cancellation, and never invokes creation. JSON is bounded to 4096 bytes before parsing; text is bounded to 500 UTF-16 characters. Malformed bodies return safe validation Problem Details; temporary service failures return generic 503 Problem Details; supported, partial and unsupported drafts return 200. Responses use `no-store`.

Raw input, merchant, note, amount, prediction text and tokens must never enter logs, traces, metrics or error bodies. JSON/service exceptions are handled inside the endpoint without exporting exception objects or messages. Source text lives only in component memory and the request; there is no browser storage, hosted AI, local ML runtime, training dataset or subscription dependency. Corpus metrics use synthetic fixture labels and aggregate counts only.
