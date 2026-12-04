"use client";

import { useEffect, useRef } from "react";

// A recorded clip of Reef from --record, not the engine running in the page. The poster shows first.
export function HeroVideo() {
  const video = useRef<HTMLVideoElement>(null);

  useEffect(() => {
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
      video.current?.pause();
    } else {
      video.current?.play().catch(() => {});
    }
  }, []);

  return (
    <video
      ref={video}
      muted
      loop
      playsInline
      preload="metadata"
      poster="/media/reef-hero-poster.webp"
      aria-label="The Reef example: fish schooling over coral"
    >
      <source src="/media/reef-hero.webm" type="video/webm" />
      <source src="/media/reef-hero.mp4" type="video/mp4" />
    </video>
  );
}
