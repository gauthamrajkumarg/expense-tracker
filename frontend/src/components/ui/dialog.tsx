"use client";
import * as Primitive from "@radix-ui/react-dialog";
import type { ReactNode, RefObject } from "react";
import { Button } from "./button";
function canRestoreFocus(
  element: HTMLElement | null | undefined,
): element is HTMLElement {
  if (
    !element?.isConnected ||
    element.matches(":disabled") ||
    element.closest("[inert]")
  )
    return false;
  for (
    let current: HTMLElement | null = element;
    current;
    current = current.parentElement
  ) {
    const style = window.getComputedStyle(current);
    if (
      current.hidden ||
      style.display === "none" ||
      style.visibility === "hidden" ||
      style.visibility === "collapse"
    )
      return false;
  }
  return true;
}
export function Dialog({
  open,
  onOpenChange,
  title,
  description,
  children,
  returnFocus,
  fallbackFocus,
  sheet = false,
  dismissible = true,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description: string;
  children: ReactNode;
  returnFocus?: RefObject<HTMLElement | null>;
  fallbackFocus?: RefObject<HTMLElement | null>;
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
            const target = canRestoreFocus(returnFocus?.current)
              ? returnFocus.current
              : fallbackFocus?.current;
            if (canRestoreFocus(target)) {
              event.preventDefault();
              target.focus();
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
