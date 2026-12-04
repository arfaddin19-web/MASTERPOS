import { useEffect, useRef } from 'react';
import { useIsMutating } from '@tanstack/react-query';
import type { ReactNode } from 'react';

/**
 * Wraps a Settings tab's card(s) so the details stay visible but NOT
 * editable (every input/select/textarea/button is disabled) until the user
 * turns Edit mode on. The Edit/Lock control itself lives in the page header
 * (`AppShell` `topbarExtra`), so it costs no vertical space above the cards.
 * A completed save mutation (react-query) re-locks the panel.
 */
export function SettingsEditGuard({
  children,
  editing,
  onEditingChange,
}: {
  children: ReactNode;
  editing: boolean;
  onEditingChange: (editing: boolean) => void;
}) {
  const contentRef = useRef<HTMLDivElement | null>(null);
  const mutating = useIsMutating();
  const sawMutation = useRef(false);

  useEffect(() => {
    if (mutating > 0) {
      sawMutation.current = true;
    } else if (sawMutation.current && editing) {
      sawMutation.current = false;
      onEditingChange(false);
    }
  }, [mutating, editing, onEditingChange]);

  // Apply the lock to the live DOM after every render so controls that mount
  // late (async-loaded tabs) are covered too.
  useEffect(() => {
    const root = contentRef.current;
    if (!root) return;
    root.querySelectorAll<HTMLElement>('input, select, textarea, button').forEach((el) => {
      if (editing) el.removeAttribute('disabled');
      else el.setAttribute('disabled', '');
    });
  });

  return (
    <div ref={contentRef} style={{ opacity: editing ? 1 : 0.9 }}>
      {children}
    </div>
  );
}
