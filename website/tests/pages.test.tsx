import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import BrandPage from "@/app/(site)/brand/page";
import ExamplesPage from "@/app/(site)/examples/page";
import HomePage from "@/app/(site)/page";
import PlayPage, { generateStaticParams as playParams } from "@/app/(site)/play/[example]/page";
import DocPageRoute, { generateStaticParams as docParams } from "@/app/docs/[...slug]/page";
import DocsLayout from "@/app/docs/layout";
import DocsHome from "@/app/docs/page";
import NotFound from "@/app/not-found";
import { Nav } from "@/components/Nav";
import { examples } from "@/lib/examples";
import { navigation } from "./navigation";

function heading() {
  return screen.getByRole("heading", { level: 1 });
}

describe("site pages", () => {
  it("renders the home page", () => {
    render(<HomePage />);

    expect(heading()).toBeInTheDocument();
    const copies = screen.getAllByRole("button", { name: "Copy" }).map((button) => button.dataset.copy);
    expect(copies).toContain("dotnet add package Super");
  });

  it("renders the examples page with every example", () => {
    render(<ExamplesPage />);

    expect(heading()).toBeInTheDocument();
    for (const example of examples) {
      expect(screen.getAllByText(example.name).length, example.name).toBeGreaterThan(0);
    }
  });

  it("renders the brand page", () => {
    render(<BrandPage />);

    expect(screen.getByRole("heading", { name: "Versions" })).toBeInTheDocument();
  });

  it("renders the not found page", () => {
    render(<NotFound />);

    expect(heading()).toHaveTextContent("Nothing here");
  });

  it.each(playParams())("renders the play page for $example", async (params) => {
    const example = examples.find((e) => e.slug === params.example)!;

    render(await PlayPage({ params: Promise.resolve(params) }));

    expect(heading()).toHaveTextContent(example.name);
  });

  it("sends an unknown example to not found", async () => {
    await expect(PlayPage({ params: Promise.resolve({ example: "nope" }) })).rejects.toThrow("NEXT_NOT_FOUND");
  });
});

describe("docs pages", () => {
  it("renders the docs home inside the docs layout", async () => {
    navigation.pathname = "/docs/";

    render(<DocsLayout>{await DocsHome()}</DocsLayout>);

    expect(heading()).toBeInTheDocument();
    expect(screen.getAllByRole("navigation").length).toBeGreaterThan(0);
  });

  it.each(docParams())("renders the doc page $slug", async (params) => {
    navigation.pathname = `/docs/${params.slug.join("/")}/`;

    render(<DocsLayout>{await DocPageRoute({ params: Promise.resolve(params) })}</DocsLayout>);

    expect(heading()).not.toHaveTextContent(/^$/);
  });

  it("sends an unknown doc to not found", async () => {
    await expect(DocPageRoute({ params: Promise.resolve({ slug: ["nope"] }) })).rejects.toThrow("NEXT_NOT_FOUND");
  });
});

describe("header", () => {
  it("marks the guides tab, not docs, on a guide page", () => {
    navigation.pathname = "/docs/guides/tower-defense/";

    render(<Nav />);

    expect(screen.getByRole("link", { name: "Guides" })).toHaveClass("on");
    expect(screen.getByRole("link", { name: "Docs" })).not.toHaveClass("on");
    expect(screen.getByRole("link", { name: "Super on GitHub" })).toBeInTheDocument();
  });
});
