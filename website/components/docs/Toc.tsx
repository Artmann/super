"use client";

import { useEffect, useState } from "react";
import { TocIcon } from "@/components/icons";
import type { TocEntry } from "@/lib/docs";

// "On this page", which marks the last heading scrolled past.
export function Toc({ toc }: { toc: TocEntry[] }) {
  const [current, setCurrent] = useState(toc[0]?.id);

  useEffect(() => {
    const spy = () => {
      let last = toc[0]?.id;
      for (const entry of toc) {
        const heading = document.getElementById(entry.id);
        if (heading && heading.getBoundingClientRect().top < 160) {
          last = entry.id;
        }
      }
      setCurrent(last);
    };
    spy();
    addEventListener("scroll", spy, { passive: true });
    return () => removeEventListener("scroll", spy);
  }, [toc]);

  if (toc.length === 0) {
    return <nav className="toc" />;
  }

  return (
    <nav className="toc">
      <h5>
        <TocIcon />
        On this page
      </h5>
      {toc.map((entry) => (
        <a
          key={entry.id}
          href={`#${entry.id}`}
          className={[entry.depth === 3 ? "d3" : "", entry.id === current ? "on" : ""].join(" ").trim()}
        >
          {entry.text}
        </a>
      ))}
    </nav>
  );
}
