import type { Metadata } from "next";
import { Mark } from "@/components/Sprite";

export const metadata: Metadata = {
  title: "Brand",
  description: "Super's logo: its versions, how it looks at real sizes, and how it's built.",
};

const gridLines = Array.from({ length: 25 }, (_, i) => i);
const points: [number, number][] = [
  [11.2, 7.2],
  [17.8, 7.2],
  [6.2, 16.8],
  [12.8, 16.8],
];

export default function BrandPage() {
  return (
    <main>
      <section className="band" style={{ paddingTop: 56 }}>
        <div className="wrap">
          <span className="eye">Brand</span>
          <div className="lg-hero">
            <div>
              <div className="lg-big">
                <Mark id="mk" />
                super
              </div>
              <p className="lede">
                Two offset pills, like a switch flipped on. The top one sits five units right of the bottom one, so together they
                read as an S, and the lime knob is the charge.
              </p>
              <p className="lede" style={{ marginTop: 14 }}>
                The name is lowercase Inter at 600, set tight, so the mark does the shouting and the word stays calm.
              </p>
            </div>
            <div className="lg-stage">
              <Mark id="mk" />
            </div>
          </div>

          <div className="lg-sec">
            <h2>Versions</h2>
            <p>
              One mark, four settings. Use the gradient on dark, solid violet on light, the tile wherever a square icon is needed,
              and one colour where gradients can&apos;t go.
            </p>
            <div className="lg-var">
              <figure>
                <div className="sw" style={{ background: "#080b22" }}>
                  <span className="logo">
                    <Mark id="mk" />
                    super
                  </span>
                </div>
                <figcaption>
                  <b>On dark</b>Gradient mark, white name
                </figcaption>
              </figure>
              <figure>
                <div className="sw" style={{ background: "#f4f4fa", color: "#0b0d24" }}>
                  <span className="logo">
                    <Mark id="mk-solid" style={{ color: "#6a45ff" }} />
                    super
                  </span>
                </div>
                <figcaption>
                  <b>On light</b>Solid violet mark, ink name
                </figcaption>
              </figure>
              <figure>
                <div className="sw" style={{ background: "#0d1130" }}>
                  <Mark id="mk-tile" size={96} />
                </div>
                <figcaption>
                  <b>App icon</b>Favicon, NuGet, taskbar
                </figcaption>
              </figure>
              <figure>
                <div className="sw" style={{ background: "#6a45ff", color: "#fff" }}>
                  <span className="logo">
                    <Mark id="mk-solid" style={{ color: "#fff" }} />
                    super
                  </span>
                </div>
                <figcaption>
                  <b>One colour</b>Splash screens and print
                </figcaption>
              </figure>
            </div>
          </div>

          <div className="lg-sec">
            <h2>At real sizes</h2>
            <p>It has to work as a 16 pixel favicon and in a NuGet listing, so it&apos;s built from a few large shapes with no fine detail.</p>
            <div className="lg-sizes">
              {[64, 32, 16].map((size) => (
                <div key={`tile${size}`}>
                  <Mark id="mk-tile" size={size} />
                  {size}
                </div>
              ))}
              {[48, 24, 16].map((size) => (
                <div key={`mark${size}`}>
                  <Mark id="mk" size={size} />
                  {size}
                </div>
              ))}
              <div>
                <span className="logo">
                  <Mark id="mk" />
                  super
                </span>
                header
              </div>
            </div>
          </div>

          <div className="lg-sec">
            <h2>How it&apos;s built</h2>
            <p>It&apos;s drawn on a 24 by 24 grid so it stays sharp at whole pixel sizes.</p>
            <div className="lg-build">
              <svg viewBox="-1 -1 26 26">
                <g stroke="rgba(160,170,255,.12)" strokeWidth=".04">
                  {gridLines.map((i) => (
                    <g key={i}>
                      <line x1={i} y1={0} x2={i} y2={24} />
                      <line x1={0} y1={i} x2={24} y2={i} />
                    </g>
                  ))}
                </g>
                <g fill="rgba(123,92,255,.22)" stroke="#b2a0ff" strokeWidth=".1">
                  <rect x="7" y="3" width="15" height="8.4" rx="4.2" />
                  <rect x="2" y="12.6" width="15" height="8.4" rx="4.2" />
                </g>
                <circle cx="17.8" cy="7.2" r="2.2" fill="none" stroke="#d8ff4a" strokeWidth=".1" />
                <path d="M7 1.5v21M17 1.5v21" fill="none" stroke="#d8ff4a" strokeWidth=".06" strokeDasharray=".3 .25" />
                <g fill="#d8ff4a">
                  {points.map(([x, y]) => (
                    <circle key={`${x},${y}`} cx={x} cy={y} r=".28" />
                  ))}
                </g>
              </svg>
              <ul>
                <li>Two pills, each 15 by 8.4 units, with fully round ends and a 1.2 unit gap between them.</li>
                <li>The top pill is shifted five units right. That offset is what turns two bars into an S.</li>
                <li>The lime knob sits at the top pill&apos;s right end, where a switch&apos;s knob is when it&apos;s on.</li>
                <li>The gradient goes from soft violet to deep violet, top left to bottom right. Lime is only for the app icon.</li>
              </ul>
            </div>
          </div>
        </div>
      </section>
    </main>
  );
}
