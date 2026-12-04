"use client";

import { useEffect } from "react";

const copyIcon =
  '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5"><rect x="5" y="5" width="8.5" height="8.5" rx="1.5"/><path d="M11 5V3.5A1 1 0 0 0 10 2.5H3.5a1 1 0 0 0-1 1V10a1 1 0 0 0 1 1H5"/></svg>';
const checkIcon =
  '<svg viewBox="0 0 16 16" fill="none" stroke="#d8ff4a" stroke-width="1.8"><path d="m3 8.5 3 3 7-7"/></svg>';

// Handles every [data-copy] button on the page, including the ones in docs HTML rendered at build time.
// data-copy="code" copies the code block it sits in, "prompt" the prompt beside it, and anything else is copied as is.
export function CopyButtons() {
  useEffect(() => {
    const onClick = (event: MouseEvent) => {
      const button = (event.target as HTMLElement).closest<HTMLElement>("[data-copy]");
      if (!button) {
        return;
      }
      const kind = button.dataset.copy ?? "";
      let text = kind;
      if (kind === "prompt") {
        text = button.parentElement?.querySelector("pre")?.textContent ?? "";
      }
      if (kind === "code") {
        text = button.closest(".cg")?.querySelector("pre:not([hidden])")?.textContent ?? "";
      }
      // An icon button swaps to a check mark; a text button says "Copied".
      const isIcon = button.querySelector("svg") !== null;
      const done = () => {
        if (isIcon) {
          button.innerHTML = checkIcon;
          setTimeout(() => {
            button.innerHTML = copyIcon;
          }, 1400);
        } else {
          button.textContent = "Copied";
          setTimeout(() => {
            button.textContent = "Copy";
          }, 1400);
        }
      };
      navigator.clipboard?.writeText(text).then(done, done);
    };

    document.addEventListener("click", onClick);
    return () => document.removeEventListener("click", onClick);
  }, []);
  return null;
}
