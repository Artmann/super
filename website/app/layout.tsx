import type { Metadata, Viewport } from "next";
import { CopyButtons } from "@/components/CopyButtons";
import { Nav } from "@/components/Nav";
import { Sprite } from "@/components/Sprite";
import "./globals.css";

export const metadata: Metadata = {
  title: { default: "Super, a C# game engine", template: "%s · Super" },
  description:
    "An engine you use as a library, built to make games fast. Plain C#, an ECS world, and every part of it runs headless, so you and your agent can test what you build.",
};

export const viewport: Viewport = {
  themeColor: "#060818",
  viewportFit: "cover",
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="en">
      <head>
        <link rel="preconnect" href="https://fonts.googleapis.com" />
        <link rel="preconnect" href="https://fonts.gstatic.com" crossOrigin="" />
        {/* The CSS names these families in font shorthands throughout, so they're loaded by name. */}
        {/* eslint-disable-next-line @next/next/no-page-custom-font */}
        <link
          rel="stylesheet"
          href="https://fonts.googleapis.com/css2?family=Montserrat:wght@500;600;800;900&family=Inter:wght@400;500;600&family=JetBrains+Mono:wght@400;600&display=swap"
        />
      </head>
      <body>
        <Sprite />
        <Nav />
        {children}
        <CopyButtons />
      </body>
    </html>
  );
}
