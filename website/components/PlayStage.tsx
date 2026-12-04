"use client";

import { useState } from "react";
import { gamesUrl } from "@/lib/site";

type Stage = "idle" | "loading" | "playing" | "missing";

// Shows the example's picture until the player clicks, then loads its browser build in a frame.
// The build is checked first, so a site without builds says how to run the example instead of showing a 404.
export function PlayStage({ name, folder, image }: { name: string; folder: string; image: string }) {
  const [stage, setStage] = useState<Stage>("idle");
  const page = `${gamesUrl}/${folder}/index.html`;

  const start = async () => {
    setStage("loading");
    try {
      const response = await fetch(page, { method: "HEAD" });
      setStage(response.ok ? "playing" : "missing");
    } catch {
      setStage("missing");
    }
  };

  if (stage === "playing") {
    return (
      <div className="stage on">
        <iframe src={page} title={name} allow="fullscreen; autoplay; gamepad" allowFullScreen />
      </div>
    );
  }

  return (
    <div className="stage">
      <img src={`/media/${image}.webp`} alt={name} />
      <div className="over">
        {stage === "missing" ? (
          <div className="missing">
            <b>The browser build of {name} isn&apos;t on this site yet.</b>
            <span>Run it on your own machine with the command beside this.</span>
          </div>
        ) : (
          <>
            <button className="big" type="button" aria-label={`Play ${name}`} onClick={start} disabled={stage === "loading"} />
            <div style={{ fontWeight: 500 }}>{stage === "loading" ? "Loading" : "Click to play"}</div>
          </>
        )}
      </div>
    </div>
  );
}
