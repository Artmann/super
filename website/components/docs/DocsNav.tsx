"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState } from "react";
import { CodeIcon, DownloadIcon, MenuIcon, PlayIcon, SearchIcon } from "@/components/icons";
import type { NavGroup } from "@/lib/docs";
import { github, nuget } from "@/lib/site";

const hrefOf = (slug: string) => (slug ? `/docs/${slug}/` : "/docs/");

// The sidebar. On a phone it folds into a bar that shows where you are and opens the list.
export function DocsNav({ nav }: { nav: NavGroup[] }) {
  const pathname = usePathname();
  const [open, setOpen] = useState(false);

  const current = nav
    .flatMap((group) => group.pages.map((page) => ({ group: group.title, page })))
    .find(({ page }) => hrefOf(page.slug) === pathname);

  return (
    <>
      <button className="dmob" type="button" onClick={() => setOpen(!open)} aria-expanded={open}>
        <MenuIcon size={16} />
        {current ? (
          <>
            {current.group} <span>›</span> <b>{current.page.title}</b>
          </>
        ) : (
          <b>Docs</b>
        )}
      </button>
      <aside className={`dnav${open ? " open" : ""}`}>
        <button className="search" type="button" data-search>
          <SearchIcon />
          Search…<kbd className="k2">Ctrl K</kbd>
        </button>
        <div className="anchors">
          <a href={github}>
            <span className="ic">
              <CodeIcon />
            </span>
            GitHub
          </a>
          <Link href="/examples/">
            <span className="ic">
              <PlayIcon />
            </span>
            Play the examples
          </Link>
          <a href={nuget}>
            <span className="ic">
              <DownloadIcon />
            </span>
            NuGet
          </a>
        </div>
        {nav.map((group) => (
          <div key={group.title}>
            <h5>{group.title}</h5>
            {group.pages.map((page) => (
              <Link
                key={page.file}
                className={`p${hrefOf(page.slug) === pathname ? " on" : ""}`}
                href={hrefOf(page.slug)}
                onClick={() => setOpen(false)}
              >
                {page.title}
              </Link>
            ))}
          </div>
        ))}
      </aside>
    </>
  );
}
