import type { Metadata } from "next";
import { ExampleBrowser } from "@/components/ExampleBrowser";

export const metadata: Metadata = {
  title: "Examples",
  description: "Small games and scenes made with Super, each built to show one part of it. Play them in your browser.",
};

export default function ExamplesPage() {
  return (
    <main>
      <section className="band" style={{ paddingTop: 56 }}>
        <div className="wrap">
          <span className="eye">Examples</span>
          <h1 className="disp" style={{ fontSize: "clamp(44px,6.5vw,88px)", fontWeight: 900 }}>
            Pick one and play it
          </h1>
          <p className="lede" style={{ marginTop: 14 }}>
            Small games and scenes, each built to show one part of Super. They run in your browser through WebGPU, and every
            one links to its source.
          </p>
          <ExampleBrowser />
        </div>
      </section>
    </main>
  );
}
