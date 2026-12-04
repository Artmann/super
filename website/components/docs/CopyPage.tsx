"use client";

import { useEffect, useRef, useState } from "react";
import { ChatIcon, ChevronIcon, CopyIcon, PageIcon } from "@/components/icons";

// The "Copy page" menu: the page's Markdown for a coding agent, the raw file, or a chat about it.
export function CopyPage({ markdownUrl }: { markdownUrl: string }) {
  const [open, setOpen] = useState(false);
  const [label, setLabel] = useState("Copy page");
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const close = (event: MouseEvent) => {
      if (!box.current?.contains(event.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener("click", close);
    return () => document.removeEventListener("click", close);
  }, []);

  const copy = async () => {
    setOpen(false);
    try {
      const text = await (await fetch(markdownUrl)).text();
      await navigator.clipboard.writeText(text);
      setLabel("Copied");
    } catch {
      setLabel("Couldn't copy");
    }
    setTimeout(() => setLabel("Copy page"), 1400);
  };

  const askClaude = () => {
    setOpen(false);
    const question = `Read ${window.location.origin}${markdownUrl} so you can answer questions about it.`;
    window.open(`https://claude.ai/new?q=${encodeURIComponent(question)}`, "_blank", "noopener");
  };

  return (
    <div className="copyp" ref={box}>
      <button type="button" onClick={() => setOpen(!open)} aria-expanded={open}>
        <CopyIcon />
        {label}
        <ChevronIcon />
      </button>
      <div className={`menu${open ? " on" : ""}`}>
        <a role="button" tabIndex={0} onClick={copy}>
          <CopyIcon />
          Copy page<span>As Markdown, for your coding agent</span>
        </a>
        <a href={markdownUrl} target="_blank" rel="noopener" onClick={() => setOpen(false)}>
          <PageIcon />
          View as Markdown<span>The page as plain text</span>
        </a>
        <a role="button" tabIndex={0} onClick={askClaude}>
          <ChatIcon />
          Open in Claude<span>Ask questions about this page</span>
        </a>
      </div>
    </div>
  );
}
