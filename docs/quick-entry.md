# Deterministic Quick Entry

Quick Entry prepares a draft; it does not create a transaction. Every draft requires review. The editable preview uses the ordinary transaction form, and only **Confirm and save transaction** invokes the ordinary create endpoint. Escape/Close retains the original text. Add transaction remains the manual fallback. Alt+Q focuses Quick Entry when an editor is not already open.

If a save response is lost or uncertain, the preview closes and the workspace displays the actual submitted values, including your edits. Both create entry points stay blocked until the server confirms the same keyed save. Use **Retry same save** to resend the exact request and operation UUID; a matching receipt returns its original transaction ID and result without adding another transaction. A page reload restores the pending request from profile-scoped browser session storage. A different payload with the same UUID conflicts and leaves recovery blocked. History, an empty list, or a similar entry cannot acknowledge or clear the pending save. After confirmation, an explicit new submission receives a new UUID, so legitimate identical transactions remain possible.

## Supported grammar

One line, at most 500 characters, in this order:

```text
[type] [currency] [amount] [currency] [at merchant] [on date] [account: name] [category: name]
```

- Expense keywords: `expense`, `spent`, `paid`. Income keywords: `income`, `earned`, `received`, `salary`. Keywords and ISO codes are case insensitive.
- One positive, exactly representable .NET decimal amount, with up to 28 fractional digits when exactly representable. Without a locale, a dot is a decimal separator and a comma is a decimal separator only with one or two fractional digits; grouping is unsupported. Selecting `en-US` or `en-GB` permits comma-separated groups of exactly three digits and a dot decimal separator (`1,234.50`). Selecting `de-DE` permits dot-separated groups of exactly three digits and a comma decimal separator (`1.234,50`). Ungrouped integers are valid in each mode. Other or malformed grouping is unsupported. Transport amounts remain invariant decimal strings.
- One supported ISO currency code, before or after the amount, or the unambiguous symbols `€`, `£`, `₹`, `฿`. `$` and `¥` are always unsupported, including when another currency is also present.
- Valid ISO calendar dates (`YYYY-MM-DD`) work in every mode. The selected locale additionally permits `MM/DD/YYYY` for `en-US`, `DD/MM/YYYY` for `en-GB`, and `DD.MM.YYYY` for `de-DE`. Non-ISO dates without a locale are unsupported. `today` and `yesterday` use the optional user-local calendar date supplied in the request, never server time; without it the date remains unresolved. Missing dates stay blank.
- Merchant and reference names start with a Unicode letter and contain only letters, spaces, dots, apostrophes or hyphens. Digit-containing names require manual entry. Merchant is an independent editable field (up to 200 characters); Note is separate and is never populated from merchant.
- Complete reserved ISO currency tokens or currency symbols in merchant/account/category tails are ambiguous and require manual entry, even if the amount already has a currency. Currency substrings inside longer names and ordinary non-currency three-letter words remain valid names.
- A narrowly formed unsupported transfer or split, such as `transfer 100 USD`, preserves only its safely recognized positive amount and unambiguous currency. The operation/type and every other field remain unresolved and require manual completion.
- Account/category clauses may appear in either order, once each. Names must match exactly, ignoring case, and identify a single eligible reference. Duplicate names stay unresolved.
- The keyword, amount, currency, date and reference clauses can be missing. Standalone clauses such as `at Cafe`, `on 2026-10-06`, and `account: Wallet` are supported partial drafts. Missing fields without a safe labeled suggestion require manual completion. Unknown remaining prose is unsupported.

Examples with synthetic values:

```text
spent 12,50 THB at Cafe on 2026-10-06
income USD 1200 on 2026-10-06
expense €12.50 on 2026-10-06
paid 12 THB on 2026-10-06 account: Wallet category: Dining
at Cafe
```

With `en-US` and local-date context: `spent 1,234.50 USD at Coffee on today`. With `de-DE`: `spent 1.234,50 EUR on 06.10.2026`. With `en-GB`: `salary 1200 GBP on 06/10/2026`.

Unsupported transfers, splits, refunds, fees, written numbers, multiple amounts/currencies/dates, zero/negative amounts, excess precision, OCR-like mistakes, multiline/control characters and unknown prose return a draft with unresolved fields and an unsupported message. There is no extraction from arbitrary prose. Conservative false negatives are intentional.

## Suggestions and safety

Sources are `explicit`, `history`, `rule`, `default`, or `unresolved`; confidence labels are `high`, `medium`, `low`, or `none`. These are deterministic provenance/uncertainty labels, not calibrated probability estimates. They never authorize saving. `RequiresReview` is always true.

An omitted currency can use the authenticated owner's configured home currency, marked `default`/`low` with a warning. A uniquely named or explicitly preferred active owned account takes precedence for an omitted currency. An optional preferred account is itself a `default`/`low` suggestion only when owned, active and compatible with the resolved currency; an inaccessible or incompatible preference never leaks another owner's data or becomes a confirmed choice. The browser offers an explicit locale/preferred-account selector and sends its local calendar date; these choices remain in component memory.

Exact normalized merchant matches use at most the owner's most recent 100 non-deleted transactions for that merchant, respecting currency and type. Normalization uses Unicode compatibility normalization, collapsed whitespace and invariant uppercase. The owner/normalized-merchant/date index bounds the history lookup; notes never act as merchant history. No training store is added. Consistent history can suggest type/account/category as `history`/`medium`; conflicting histories stay unresolved. Account suggestions require an active owned account of the resolved currency. Category suggestions require an active owned or system category of the resolved type. A single eligible account can be suggested as `rule`/`medium`. Without matching history or an explicit category, `salary` can suggest a unique eligible `Salary` category; merchant words `coffee`, `breakfast`, `lunch`, `dinner`, or `groceries` can suggest a unique eligible `Food` category, also `rule`/`medium`. Duplicate or missing candidates stay unresolved; there is no arbitrary category default. Relative dates are `rule`/`medium`. All non-explicit suggestions carry a review warning. Choosing another account in review explicitly corrects the draft currency before normal server validation.

`POST /api/transactions/interpret` requires authentication, has its own per-owner limit of 20 requests/minute without queuing, forwards request cancellation, and never invokes creation. JSON is bounded to 4096 bytes before parsing; text is bounded to 500 UTF-16 characters. Malformed bodies return safe validation Problem Details; temporary service failures return generic 503 Problem Details; supported, partial and unsupported drafts return 200. Responses use `no-store`.

Optional request context is `localDate` (ISO calendar date), `preferredAccountId` (UUID), and `locale` (`en-US`, `en-GB`, or `de-DE`). Omitting context keeps the conservative baseline behavior. The corpus gates assert exact values/provenance for supported baseline and locale examples, mandatory review for all drafts, and wholly unresolved output for unsupported/adversarial inputs; counts, not source text, are reported.

Raw input, merchant, note, amount, prediction text and tokens must never enter logs, traces, metrics or error bodies. JSON/service exceptions are handled inside the endpoint without exporting exception objects or messages. Source text lives only in component memory and the request. The submitted transaction fields and operation UUID are retained in profile-scoped browser session storage until save confirmation; the interpretation source text is never stored there. There is no hosted AI, local ML runtime, training dataset or subscription dependency. Corpus metrics use synthetic fixture labels and aggregate counts only.
