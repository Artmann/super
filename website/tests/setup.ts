import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterEach, vi } from "vitest";
import { navigation } from "./navigation";

// The pages run outside Next.js here, so the router hooks get the path a test sets and notFound()
// throws a plain error that a test can catch.
vi.mock("next/navigation", async () => {
  const { navigation } = await import("./navigation");
  return {
    usePathname: () => navigation.pathname,
    useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn(), back: vi.fn() }),
    notFound: () => {
      throw new Error("NEXT_NOT_FOUND");
    },
  };
});

// jsdom has no media queries and doesn't play video.
Object.defineProperty(window, "matchMedia", {
  writable: true,
  value: (query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    dispatchEvent: () => false,
  }),
});
HTMLMediaElement.prototype.play = () => Promise.resolve();
HTMLMediaElement.prototype.pause = () => {};

// Shiki unpacks its inlined WebAssembly with Blob.stream(), which jsdom's Blob doesn't have.
if (!Blob.prototype.stream) {
  Blob.prototype.stream = function (this: Blob) {
    return new ReadableStream<Uint8Array<ArrayBuffer>>({
      start: async (controller) => {
        controller.enqueue(new Uint8Array(await this.arrayBuffer()));
        controller.close();
      },
    });
  };
}

afterEach(() => {
  cleanup();
  navigation.pathname = "/";
});
