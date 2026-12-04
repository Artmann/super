"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { BookIcon, ListIcon, PageIcon, PlayIcon } from "@/components/icons";
import { github } from "@/lib/site";

export function DocsTabs() {
  const guides = usePathname().startsWith("/docs/guides");
  return (
    <nav className="dtabs">
      <div className="tin">
        <Link className={guides ? "" : "on"} href="/docs/">
          <PageIcon />
          Documentation
        </Link>
        <Link className={guides ? "on" : ""} href="/docs/guides/">
          <BookIcon />
          Guides
        </Link>
        <Link href="/examples/">
          <PlayIcon />
          Examples
        </Link>
        <a href={`${github}/blob/main/CHANGELOG.md`}>
          <ListIcon />
          Changelog
        </a>
      </div>
    </nav>
  );
}
