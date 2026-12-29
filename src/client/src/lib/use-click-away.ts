import { useEffect, type RefObject } from 'react';

/** Calls `close` when the user presses outside `ref` or hits Escape, while `active`. */
export function useClickAway(
  ref: RefObject<HTMLElement | null>,
  active: boolean,
  close: () => void,
) {
  useEffect(() => {
    if (!active) return;
    const onPointer = (event: PointerEvent) => {
      if (ref.current && !ref.current.contains(event.target as Node)) close();
    };
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') close();
    };
    document.addEventListener('pointerdown', onPointer);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('pointerdown', onPointer);
      document.removeEventListener('keydown', onKey);
    };
  }, [ref, active, close]);
}

/**
 * Pop-up menus built on <details> (Filters, the profile menu) close on a press outside them or on Escape.
 * One listener covers every `details[data-popover]` on the page.
 */
export function useDetailsPopovers() {
  useEffect(() => {
    const closeOthers = (target: Node | null) => {
      document
        .querySelectorAll<HTMLDetailsElement>('details[data-popover][open]')
        .forEach((item) => {
          if (!target || !item.contains(target)) item.open = false;
        });
    };
    const onPointer = (event: PointerEvent) => closeOthers(event.target as Node);
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') closeOthers(null);
    };
    document.addEventListener('pointerdown', onPointer);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('pointerdown', onPointer);
      document.removeEventListener('keydown', onKey);
    };
  }, []);
}
