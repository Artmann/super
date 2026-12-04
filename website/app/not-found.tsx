import Link from "next/link";
import { Footer } from "@/components/Footer";

export default function NotFound() {
  return (
    <>
      <main>
        <section className="band" style={{ paddingTop: 96, minHeight: "60svh" }}>
          <div className="wrap">
            <span className="eye">404</span>
            <h1 className="disp" style={{ fontSize: "clamp(44px,6.5vw,88px)", fontWeight: 900 }}>
              Nothing here
            </h1>
            <p className="lede" style={{ marginTop: 14 }}>
              The page may have moved. The docs and the examples are a good place to look.
            </p>
            <div className="ctas" style={{ marginTop: 28 }}>
              <Link className="btn go" href="/docs/">
                Read the docs <span className="ar">→</span>
              </Link>
              <Link className="btn" href="/">
                Home
              </Link>
            </div>
          </div>
        </section>
      </main>
      <Footer />
    </>
  );
}
