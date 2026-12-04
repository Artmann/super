import Link from "next/link";
import { github, nuget } from "@/lib/site";
import { Mark } from "./Sprite";

export function Footer() {
  return (
    <footer className="band">
      <div className="wrap">
        <div>
          <Link className="logo" href="/">
            <Mark />
            super
          </Link>
          <p style={{ marginTop: 12, maxWidth: "34ch" }}>A C# game engine you use as a library. MIT licensed.</p>
        </div>
        <div>
          <h4>Learn</h4>
          <Link href="/docs/getting-started/">Getting started</Link>
          <Link href="/docs/guides/">Guides</Link>
          <Link href="/docs/agents/">Working with agents</Link>
        </div>
        <div>
          <h4>Explore</h4>
          <Link href="/examples/">Examples</Link>
          <a href={`${github}/blob/main/CHANGELOG.md`}>Changelog</a>
          <Link href="/docs/roadmap/">Roadmap</Link>
        </div>
        <div>
          <h4>Project</h4>
          <a href={github}>GitHub</a>
          <a href={nuget}>NuGet</a>
          <a href={`${github}/issues`}>Issues</a>
        </div>
      </div>
    </footer>
  );
}
