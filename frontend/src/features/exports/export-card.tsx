"use client";
import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
export function ExportCard() {
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState("");
  async function download() {
    if (pending) return;
    setPending(true);
    setNotice("");
    try {
      const response = await fetch("/api/export", {
        cache: "no-store",
        signal: AbortSignal.timeout(60_000),
      });
      if (!response.ok) throw new Error();
      const url = URL.createObjectURL(await response.blob());
      const anchor = document.createElement("a");
      anchor.href = url;
      anchor.download = "expense-tracker-export.zip";
      anchor.click();
      URL.revokeObjectURL(url);
      setNotice("Export downloaded.");
    } catch {
      setNotice("We could not prepare your export. Try again.");
    } finally {
      setPending(false);
    }
  }
  return (
    <Card className="space-y-3">
      <h2 className="text-2xl font-bold">Your data</h2>
      <p className="text-muted-foreground">
        Download a private ZIP of your ledger data and calculation records.
      </p>
      <Button disabled={pending} onClick={() => void download()}>
        {pending ? "Preparing export…" : "Download my data"}
      </Button>
      <p role="status">{notice}</p>
    </Card>
  );
}
