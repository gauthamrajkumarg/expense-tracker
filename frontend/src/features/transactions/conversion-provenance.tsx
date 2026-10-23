import type { TransactionNormalization } from "./types";

export function ConversionProvenance({
  normalization,
}: {
  normalization: TransactionNormalization;
}) {
  return (
    <details className="mt-2 min-w-0 rounded-lg border p-2 text-sm">
      <summary
        role="button"
        className="min-h-11 cursor-pointer p-2 font-semibold focus-visible:outline-2 focus-visible:outline-offset-2"
      >
        Conversion details
      </summary>
      <dl className="mt-2 grid min-w-0 gap-2 break-words">
        <div>
          <dt className="font-medium">Status</dt>
          <dd>{normalization.status}</dd>
        </div>
        <div>
          <dt className="font-medium">Direction and rate</dt>
          <dd>
            {normalization.rate === null
              ? "No rate available"
              : `1 ${normalization.sourceCurrency} = ${normalization.rate} ${normalization.targetCurrency}`}
          </dd>
        </div>
        <div>
          <dt className="font-medium">Rate source</dt>
          <dd>{normalization.provider}</dd>
        </div>
        <div>
          <dt className="font-medium">Data set</dt>
          <dd>{normalization.dataSetVersion}</dd>
        </div>
        <div>
          <dt className="font-medium">Calendar effective date</dt>
          <dd>
            <time dateTime={normalization.effectiveDate}>
              {normalization.effectiveDate}
            </time>
          </dd>
        </div>
        {normalization.effectiveAt && (
          <div>
            <dt className="font-medium">Effective timestamp</dt>
            <dd>{normalization.effectiveAt}</dd>
          </div>
        )}
        <div>
          <dt className="font-medium">Retrieved at</dt>
          <dd>{normalization.retrievedAt}</dd>
        </div>
        <div>
          <dt className="font-medium">Rounding</dt>
          <dd>
            {normalization.roundingRule}; scale {normalization.scale}
          </dd>
        </div>
        {normalization.derivation && (
          <div>
            <dt className="font-medium">Derivation</dt>
            <dd>{normalization.derivation}</dd>
          </div>
        )}
        {normalization.reason && (
          <div>
            <dt className="font-medium">Reason</dt>
            <dd>{normalization.reason}</dd>
          </div>
        )}
      </dl>
    </details>
  );
}
