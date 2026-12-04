"use client";

import Link from "next/link";
import { useState } from "react";
import { type Example, examples, featured, filters } from "@/lib/examples";
import { sourceUrl } from "@/lib/site";

const featuredExamples = featured.map((slug) => examples.find((e) => e.slug === slug)).filter((e): e is Example => !!e);

export function ExampleBrowser() {
  const [picked, setPicked] = useState(0);
  const [filter, setFilter] = useState("All");
  const main = featuredExamples[picked];

  return (
    <>
      <div className="launcher">
        <div className="main">
          <img src={`/media/${main.image}.webp`} alt="" />
          <div className="txt">
            <h2 className="disp">{main.name}</h2>
            <p>{main.summary}</p>
            <div style={{ display: "flex", gap: 8, flexWrap: "wrap", marginTop: 6 }}>
              <Link className="btn go" href={`/play/${main.slug}/`}>
                Play <span className="ar">→</span>
              </Link>
              <a className="btn" href={sourceUrl(`examples/${main.folder}`)} target="_blank" rel="noopener">
                Source
              </a>
            </div>
          </div>
        </div>
        <div className="rail">
          {featuredExamples.map((example, i) => (
            <button key={example.slug} type="button" className={i === picked ? "on" : ""} onClick={() => setPicked(i)}>
              <img src={`/media/${example.image}.webp`} alt="" />
              <span>{example.name}</span>
            </button>
          ))}
        </div>
      </div>
      <div className="filters">
        {filters.map((f) => (
          <button key={f} className={`chip${f === filter ? " on" : ""}`} type="button" onClick={() => setFilter(f)}>
            {f === "Game" ? "Games" : f}
          </button>
        ))}
      </div>
      <div className="exlist">
        {examples.map((example) => (
          <Link
            key={example.slug}
            className="ex"
            href={`/play/${example.slug}/`}
            hidden={filter !== "All" && !example.tags.includes(filter)}
          >
            <img loading="lazy" src={`/media/${example.image}.webp`} alt="" />
            <div>
              <h3>{example.name}</h3>
              <p>{example.summary}</p>
              <div className="tg">{example.tags.join(" · ")}</div>
            </div>
            <div className="acts">
              <span className="btn">
                Play <span className="ar">→</span>
              </span>
            </div>
          </Link>
        ))}
      </div>
    </>
  );
}
