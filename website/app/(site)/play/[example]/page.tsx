import type { Metadata } from "next";
import Link from "next/link";
import { notFound } from "next/navigation";
import { PlayStage } from "@/components/PlayStage";
import { examples, findExample } from "@/lib/examples";
import { sourceUrl } from "@/lib/site";

type Props = { params: Promise<{ example: string }> };

export function generateStaticParams() {
  return examples.map((example) => ({ example: example.slug }));
}

export const dynamicParams = false;

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const example = findExample((await params).example);
  return { title: example?.name, description: example?.summary };
}

export default async function PlayPage({ params }: Props) {
  const example = findExample((await params).example);
  if (!example) {
    notFound();
  }
  // The five that follow this one in the list, wrapping round, so every page suggests different ones.
  const at = examples.indexOf(example);
  const next = [...examples.slice(at + 1), ...examples.slice(0, at)].slice(0, 5);

  return (
    <main>
      <section className="band" style={{ paddingTop: 28 }}>
        <div className="wrap">
          <Link href="/examples/" style={{ color: "var(--dim)", fontSize: 14 }}>
            ← Examples
          </Link>
          <div className="player">
            <div>
              <PlayStage name={example.name} folder={example.folder} image={example.image} />
              <div style={{ marginTop: 28 }}>
                <span className="eye">{example.tags.join(" · ")}</span>
                <h1 className="disp" style={{ fontSize: "clamp(44px,6vw,80px)", fontWeight: 900 }}>
                  {example.name}
                </h1>
                <p className="lede" style={{ marginTop: 12 }}>
                  {example.about}
                </p>
              </div>
            </div>
            <aside className="side">
              {example.controls && (
                <section>
                  <h4>Controls</h4>
                  <div className="keys">
                    {example.controls.map(([key, what]) => (
                      <div key={key} style={{ display: "contents" }}>
                        <kbd className="key">{key}</kbd>
                        <span>{what}</span>
                      </div>
                    ))}
                  </div>
                </section>
              )}
              <section>
                <h4>What it shows</h4>
                <p style={{ color: "var(--dim)", fontSize: 14.5 }}>{example.shows}</p>
              </section>
              <section>
                <h4>Run it yourself</h4>
                <div className="run">dotnet run -c Release --project examples/{example.folder}</div>
                <div style={{ display: "flex", flexDirection: "column", gap: 10, marginTop: 18 }}>
                  <a className="link" href={sourceUrl(`examples/${example.folder}`)}>
                    Source on GitHub →
                  </a>
                  {example.guide && (
                    <Link className="link" href={example.guide.href}>
                      {example.guide.title} →
                    </Link>
                  )}
                </div>
              </section>
            </aside>
          </div>
          <h3 style={{ marginTop: 56 }}>Play next</h3>
          <div className="next">
            {next.map((e) => (
              <Link key={e.slug} href={`/play/${e.slug}/`}>
                <img loading="lazy" src={`/media/${e.image}.webp`} alt="" />
                {e.name}
              </Link>
            ))}
          </div>
        </div>
      </section>
    </main>
  );
}
