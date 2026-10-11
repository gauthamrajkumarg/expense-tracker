"use client";
import * as Primitive from "@radix-ui/react-dialog";
import type { ReactNode, RefObject } from "react";
import { Button } from "./button";
export function Dialog({
  open,
  onOpenChange,
  title,
  description,
  children,
  returnFocus,
  sheet = false,
  dismissible = true,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description: string;
  children: ReactNode;
  returnFocus?: RefObject<HTMLElement | null>;
  sheet?: boolean;
  dismissible?: boolean;
}) {
  return (
    <Primitive.Root
      open={open}
      onOpenChange={(value) => {
        if (value || dismissible) onOpenChange(value);
      }}
    >
      <Primitive.Portal>
        <Primitive.Overlay className="workspace-overlay" />
        <Primitive.Content
          className={sheet ? "workspace-sheet" : "workspace-dialog"}
          onEscapeKeyDown={(event) => {
            if (!dismissible) event.preventDefault();
          }}
          onInteractOutside={(event) => {
            if (!dismissible) event.preventDefault();
          }}
          onCloseAutoFocus={(event) => {
            if (returnFocus?.current) {
              event.preventDefault();
              returnFocus.current.focus();
            }
          }}
        >
          <div className="flex min-w-0 items-start justify-between gap-3">
            <div className="min-w-0">
              <Primitive.Title className="text-2xl font-bold">
                {title}
              </Primitive.Title>
              <Primitive.Description className="text-muted-foreground mt-2">
                {description}
              </Primitive.Description>
            </div>
            <Primitive.Close asChild>
              <Button
                type="button"
                variant="ghost"
                disabled={!dismissible}
                aria-label="Close editor"
              >
                Close
              </Button>
            </Primitive.Close>
          </div>
          {children}
        </Primitive.Content>
      </Primitive.Portal>
    </Primitive.Root>
  );
}
