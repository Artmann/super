import { describe, expect, it } from "vitest";
import { getNav, getPage, getSearchIndex, getSlugs, hrefOf } from "@/lib/docs";

describe("docs", () => {
  it("builds the sidebar from the docs and guides tables", () => {
    const nav = getNav();
    const slugs = nav.flatMap((group) => group.pages.map((page) => page.slug));

    expect(nav.length).toBeGreaterThan(1);
    expect(slugs).toContain("guides/tower-defense");
    expect(slugs).toContain("command-line");
  });

  it("builds a page for every slug, with a heading and a body", async () => {
    const slugs = getSlugs();
    expect(slugs.length).toBeGreaterThan(10);

    for (const slug of slugs) {
      const page = await getPage(slug);
      expect(page, slug).toBeDefined();
      expect(page!.heading, slug).not.toBe("");
      expect(page!.html.length, slug).toBeGreaterThan(100);
    }
  });

  it("rewrites every link to a Markdown file, also inside tables", async () => {
    for (const slug of ["", ...getSlugs()]) {
      const page = await getPage(slug);
      const markdownLinks = [...page!.html.matchAll(/href="([^"]+)"/g)]
        .map((match) => match[1])
        .filter((href) => !href.startsWith("http") && /\.md(#|$)/.test(href));

      expect(markdownLinks, slug).toEqual([]);
    }
  });

  it("links the guides index to the guide pages", async () => {
    const page = await getPage("guides");

    expect(page!.html).toContain(`href="${hrefOf("guides/tower-defense")}"`);
  });

  it("returns nothing for a page that isn't in the tables", async () => {
    expect(await getPage("no-such-page")).toBeUndefined();
  });

  it("indexes every page for search", async () => {
    const index = await getSearchIndex();

    expect(index.length).toBeGreaterThanOrEqual(getSlugs().length);
    expect(index.every((entry) => entry.title !== "" && entry.href.startsWith("/docs"))).toBe(true);
  });
});
