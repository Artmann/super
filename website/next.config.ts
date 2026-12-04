import type { NextConfig } from "next";

// The site is plain files, so it can be served from GitHub Pages or any static host.
// Static export doesn't support cache components or partial prefetching yet.
const nextConfig: NextConfig = {
  output: "export",
  trailingSlash: true,
  images: { unoptimized: true },
};

export default nextConfig;
