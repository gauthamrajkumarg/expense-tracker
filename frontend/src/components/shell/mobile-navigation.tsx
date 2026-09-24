"use client";
import * as Dialog from "@radix-ui/react-dialog";
import { Menu, X } from "lucide-react";
import { useState } from "react";
import { Button } from "@/components/ui/button";
export function MobileNavigation() {
  const [open, setOpen] = useState(false);
  return (
    <Dialog.Root open={open} onOpenChange={setOpen}>
      <Dialog.Trigger asChild>
        <Button variant="ghost" size="icon" aria-label="Open navigation">
          <Menu aria-hidden="true" />
        </Button>
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 bg-black/40" />
        <Dialog.Content
          aria-label="Navigation"
          className="bg-card fixed inset-y-0 right-0 w-72 p-6 shadow-xl"
        >
          <Dialog.Title className="text-lg font-bold">Navigation</Dialog.Title>
          <Dialog.Close asChild>
            <Button
              variant="ghost"
              size="icon"
              aria-label="Close navigation"
              className="absolute top-4 right-4"
            >
              <X aria-hidden="true" />
            </Button>
          </Dialog.Close>
          <nav aria-label="Mobile" className="mt-8 grid gap-4">
            <a href="#overview" onClick={() => setOpen(false)}>
              Overview
            </a>
            <a href="#states" onClick={() => setOpen(false)}>
              Experience states
            </a>
          </nav>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
