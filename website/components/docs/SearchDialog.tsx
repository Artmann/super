"use client";

import { useRouter } from "next/navigation";
import { useEffect, useMemo, useRef, useState } from "react";
import { SearchIcon } from "@/components/icons";
import type { SearchEntry } from "@/lib/docs";

// Ctrl K, or any [data-search] button, opens it. The index of pages and headings is fetched the first time.
export function SearchDialog() {
  const router = useRouter();
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState(0);
  const [entries, setEntries] = useState<SearchEntry[]>([]);
  const input = useRef<HTMLInputElement>(null);

  const q = query.trim().toLowerCase();
  const hits = useMemo(() => {
    if (!q) {
      return entries.filter((entry) => !entry.href.includes("#")).slice(0, 7);
    }
    return entries
      .filter((entry) => entry.title.toLowerCase().includes(q) || entry.where.toLowerCase().includes(q))
      .sort((a, b) => Number(!a.title.toLowerCase().startsWith(q)) - Number(!b.title.toLowerCase().startsWith(q)))
      .slice(0, 9);
  }, [entries, q]);

  const show = () => {
    setQuery("");
    setSelected(0);
    setOpen(true);
    if (entries.length === 0) {
      fetch("/search.json")
        .then((response) => response.json())
        .then(setEntries)
        .catch(() => {});
    }
  };

  const go = (entry: SearchEntry | undefined) => {
    setOpen(false);
    if (entry) {
      router.push(entry.href);
    }
  };

  useEffect(() => {
    const onClick = (event: MouseEvent) => {
      if ((event.target as HTMLElement).closest("[data-search]")) {
        show();
      }
    };
    const onKey = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "k") {
        event.preventDefault();
        show();
      }
    };
    document.addEventListener("click", onClick);
    addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("click", onClick);
      removeEventListener("keydown", onKey);
    };
  });

  useEffect(() => {
    if (open) {
      input.current?.focus();
    }
  }, [open]);

  const onKeyDown = (event: React.KeyboardEvent) => {
    if (event.key === "Escape") {
      setOpen(false);
    } else if (event.key === "ArrowDown") {
      event.preventDefault();
      setSelected(Math.min(selected + 1, hits.length - 1));
    } else if (event.key === "ArrowUp") {
      event.preventDefault();
      setSelected(Math.max(selected - 1, 0));
    } else if (event.key === "Enter") {
      go(hits[selected]);
    }
  };

  return (
    <div
      className={`kmodal${open ? " on" : ""}`}
      onClick={(event) => {
        if (event.target === event.currentTarget) {
          setOpen(false);
        }
      }}
    >
      <div className="kbox" role="dialog" aria-label="Search the docs">
        <div className="kin">
          <SearchIcon />
          <input
            ref={input}
            value={query}
            placeholder="Search the docs"
            autoComplete="off"
            onChange={(event) => {
              setQuery(event.target.value);
              setSelected(0);
            }}
            onKeyDown={onKeyDown}
          />
          <kbd className="k2">Esc</kbd>
        </div>
        <div className="kres">
          {hits.length === 0 && q ? (
            <div className="none">Nothing found for “{query}”</div>
          ) : (
            <>
              {!q && <h6>Pages</h6>}
              {hits.map((hit, i) => (
                <a key={hit.href} className={i === selected ? "on" : ""} onMouseMove={() => setSelected(i)} onClick={() => go(hit)}>
                  <b>{hit.title}</b>
                  <span>{hit.where}</span>
                </a>
              ))}
            </>
          )}
        </div>
        <div className="kfoot">
          <span>↑↓ to move</span>
          <span>Enter to open</span>
          <span>Esc to close</span>
        </div>
      </div>
    </div>
  );
}
