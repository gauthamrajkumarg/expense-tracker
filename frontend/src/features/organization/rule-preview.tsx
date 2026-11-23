import { Card } from "@/components/ui/card";
import type { RulePreview as Preview } from "./types";

export function RulePreview({ preview }: { preview: Preview }) {
  return (
    <Card className="space-y-3">
      <h3 className="font-bold">
        {preview.totalMatches} matching transactions
      </h3>
      <p className="text-muted-foreground text-sm">
        {preview.winningMatches} winning · {preview.shadowedMatches} shadowed by
        a higher-priority rule · {preview.protectedMatches} protected manual or
        imported. Confirm Apply only after reviewing this sample.
      </p>
      {preview.sample.length ? (
        <ul className="space-y-2">
          {preview.sample.map((item) => (
            <li
              key={item.transactionId}
              className="min-w-0 rounded-xl border p-3 text-sm"
            >
              <strong>
                {item.merchant ?? item.description ?? "Transaction"}
              </strong>{" "}
              · {item.occurredOn} · {item.categoryAssignmentSource} category
            </li>
          ))}
        </ul>
      ) : (
        <p>No matching sample.</p>
      )}
    </Card>
  );
}
