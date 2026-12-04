"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { github } from "@/lib/site";
import { GitHubIcon } from "./icons";
import { Mark } from "./Sprite";

export function Nav() {
  const path = usePathname();
  const inGuides = path.startsWith("/docs/guides");
  const links = [
    { href: "/docs/", label: "Docs", on: path.startsWith("/docs") && !inGuides },
    { href: "/examples/", label: "Examples", on: path.startsWith("/examples") || path.startsWith("/play") },
    { href: "/docs/guides/", label: "Guides", on: inGuides },
  ];
  return (
    <nav className="nav">
      <div className="nin">
        <Link className="logo" href="/">
          <Mark />
          super
        </Link>
        <div className="links">
          {links.map((link) => (
            <Link key={link.href} href={link.href} className={link.on ? "on" : undefined}>
              {link.label}
            </Link>
          ))}
        </div>
        <div className="end">
          <a className="gh" href={github} aria-label="Super on GitHub" title="GitHub">
            <GitHubIcon size={20} />
          </a>
        </div>
      </div>
    </nav>
  );
}
