import Link from "next/link";
import { Button } from "@/components/ui/button";
import type { Results } from "./types";
const reasons: Record<string, string> = {
  review_changed:
    "New possible match appeared after your review. Upload again to review the current matches.",
  source_duplicate: "Already imported from this source.",
  source_identity_conflict: "Source identity has different financial content.",
  skipped: "You chose to skip this possible duplicate.",
  excluded: "You excluded this row.",
  retry_expired:
    "Retry window expired. Upload again; accepted rows remain protected against duplicates.",
};
export function ImportResults({
  page,
  busy,
  onPage,
}: {
  page: Results | null;
  busy: boolean;
  onPage: (cursor?: string) => void;
}) {
  return (
    <div className="space-y-4">
      <h4 className="font-bold">Row outcomes</h4>
      {!page ? (
        <p>Load results to see per-row outcomes.</p>
      ) : (
        <ul className="space-y-3">
          {page.rows.map((row) => (
            <li
              key={String(row.rowNumber)}
              className="min-w-0 rounded-xl border p-4 [overflow-wrap:anywhere]"
            >
              <p className="font-semibold">
                Row {row.rowNumber} · {row.outcome}
                {row.correctionApplied ? " · Correction applied" : ""}
              </p>
              {row.reasonCode && (
                <p>
                  {reasons[row.reasonCode] ??
                    "The server rejected this row. Review a new preview before importing it again."}
                </p>
              )}
              {row.transactionId && (
                <Link
                  href="/transactions"
                  className="inline-flex min-h-11 items-center py-2 underline"
                >
                  View ledger history
                </Link>
              )}
            </li>
          ))}
        </ul>
      )}
      <div className="flex flex-wrap gap-3">
        <Button variant="ghost" disabled={busy} onClick={() => onPage()}>
          First results page
        </Button>
        {page?.continuation && (
          <Button disabled={busy} onClick={() => onPage(page.continuation!)}>
            Next results page
          </Button>
        )}
      </div>
    </div>
  );
}
