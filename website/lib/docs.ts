// Reads the repository's docs/ folder at build time and turns each page into HTML for the site.
// The sidebar comes from the section tables in docs/README.md and docs/guides/README.md, so a
// page added there shows up here with no change to the website.
import { readFileSync } from "node:fs";
import { join, posix } from "node:path";
import GithubSlugger from "github-slugger";
import type { Element, ElementContent, Root as HastRoot } from "hast";
import { toString } from "hast-util-to-string";
import type { Root as MdastRoot, RootContent } from "mdast";
import remarkGfm from "remark-gfm";
import remarkParse from "remark-parse";
import remarkRehype from "remark-rehype";
import rehypeStringify from "rehype-stringify";
import { createHighlighter, type HighlighterGeneric, type ThemeRegistration } from "shiki";
import { unified } from "unified";
import { visit } from "unist-util-visit";
import { github } from "./site";

const docsDir = join(process.cwd(), "..", "docs");

export type NavPage = { title: string; slug: string; file: string; summary: string };
export type NavGroup = { title: string; pages: NavPage[] };
export type TocEntry = { id: string; text: string; depth: 2 | 3 };
export type SearchEntry = { title: string; where: string; href: string };

export type DocPage = NavPage & {
  section: string;
  heading: string;
  description: string;
  html: string;
  toc: TocEntry[];
  previous?: NavPage;
  next?: NavPage;
  markdownUrl: string;
  editUrl: string;
};

function read(file: string): string {
  return readFileSync(join(docsDir, file), "utf8");
}

// "guides/README.md" is the page at /docs/guides/, and "README.md" is /docs/.
function slugOf(file: string): string {
  return file.replace(/(^|\/)README\.md$/, "").replace(/\.md$/, "");
}

export function hrefOf(slug: string): string {
  return slug ? `/docs/${slug}/` : "/docs/";
}

// Reads the "| [Title](file.md) | What it covers |" tables under each "## Section" heading.
function readTables(file: string): NavGroup[] {
  const folder = posix.dirname(file);
  const groups: NavGroup[] = [];
  for (const line of read(file).split("\n")) {
    const section = line.match(/^## (.+)/);
    if (section) {
      groups.push({ title: section[1].trim(), pages: [] });
      continue;
    }
    const row = line.match(/^\|\s*\[([^\]]+)\]\(([^)#]+\.md)\)\s*\|\s*(.*?)\s*\|\s*$/);
    if (row) {
      // A table before any "## Section", like the one in guides/README.md, gets a group with no title.
      if (groups.length === 0) {
        groups.push({ title: "", pages: [] });
      }
      const target = posix.normalize(posix.join(folder, row[2]));
      groups[groups.length - 1].pages.push({
        title: row[1],
        slug: slugOf(target),
        file: target,
        summary: row[3].replace(/`/g, ""),
      });
    }
  }
  return groups.filter((group) => group.pages.length > 0);
}

let navCache: NavGroup[] | undefined;

export function getNav(): NavGroup[] {
  if (navCache) {
    return navCache;
  }
  const groups = readTables("README.md");
  const overview: NavPage = {
    title: "Overview",
    slug: "",
    file: "README.md",
    summary: "Every page in the docs, and what each one covers",
  };
  groups[0]?.pages.unshift(overview);

  // The guides get a group of their own, after the first one.
  const guides = readTables("guides/README.md").flatMap((group) => group.pages);
  if (guides.length > 0) {
    groups.splice(1, 0, { title: "Guides", pages: guides });
  }
  navCache = groups;
  return groups;
}

function allPages(): { page: NavPage; section: string }[] {
  const seen = new Set<string>();
  const pages: { page: NavPage; section: string }[] = [];
  for (const group of getNav()) {
    for (const page of group.pages) {
      if (!seen.has(page.file)) {
        seen.add(page.file);
        pages.push({ page, section: group.title });
      }
    }
  }
  return pages;
}

export function getSlugs(): string[] {
  return allPages()
    .map(({ page }) => page.slug)
    .filter((slug) => slug !== "");
}

// Syntax colours from the site's palette, so docs code matches the code on the home page.
const theme: ThemeRegistration = {
  name: "super",
  type: "dark",
  colors: { "editor.background": "#00000000", "editor.foreground": "#c6cae4" },
  tokenColors: [
    { settings: { foreground: "#c6cae4" } },
    { scope: ["comment", "punctuation.definition.comment"], settings: { foreground: "#5d6390" } },
    { scope: ["keyword", "storage", "storage.type", "storage.modifier", "keyword.operator.new", "constant.language"], settings: { foreground: "#b49bff" } },
    { scope: ["entity.name.type", "entity.name.class", "entity.name.interface", "entity.name.struct", "support.type", "support.class", "entity.name.tag", "support.type.property-name"], settings: { foreground: "#7cd6ff" } },
    { scope: ["string", "string.quoted", "punctuation.definition.string"], settings: { foreground: "#c9ef6a" } },
    { scope: ["constant.numeric", "constant.character"], settings: { foreground: "#ffb86b" } },
  ],
};

const languages: Record<string, { lang: string; label: string }> = {
  csharp: { lang: "csharp", label: "C#" },
  cs: { lang: "csharp", label: "C#" },
  json: { lang: "json", label: "JSON" },
  xml: { lang: "xml", label: "XML" },
  glsl: { lang: "glsl", label: "GLSL" },
  markdown: { lang: "markdown", label: "Markdown" },
};

let highlighter: Promise<HighlighterGeneric<string, string>> | undefined;

function getHighlighter() {
  highlighter ??= createHighlighter({
    themes: [theme],
    langs: ["csharp", "json", "xml", "glsl", "markdown"],
  }) as Promise<HighlighterGeneric<string, string>>;
  return highlighter;
}

const shellCommand = /^(dotnet|winget|brew|git|cd|npm|npx|export|set|\$)\b/;

function copyButton(): Element {
  return {
    type: "element",
    tagName: "button",
    properties: { type: "button", dataCopy: "code", ariaLabel: "Copy" },
    children: [
      {
        type: "element",
        tagName: "svg",
        properties: { viewBox: "0 0 16 16", fill: "none", stroke: "currentColor", strokeWidth: "1.5" },
        children: [
          { type: "element", tagName: "rect", properties: { x: "5", y: "5", width: "8.5", height: "8.5", rx: "1.5" }, children: [] },
          { type: "element", tagName: "path", properties: { d: "M11 5V3.5A1 1 0 0 0 10 2.5H3.5a1 1 0 0 0-1 1V10a1 1 0 0 0 1 1H5" }, children: [] },
        ],
      },
    ],
  };
}

// Points a link in a doc at its page on this site, its file on GitHub, or leaves it alone.
function rewriteHref(href: string, file: string, pages: Map<string, string>): string {
  if (/^[a-z]+:/i.test(href) || href.startsWith("#")) {
    return href;
  }
  const [path, hash] = href.split("#");
  const target = posix.normalize(posix.join(posix.dirname(file), path));
  const anchor = hash ? `#${hash}` : "";
  if (target.startsWith("media/")) {
    return `/doc-media/${target.slice("media/".length)}`;
  }
  if (target.startsWith("../")) {
    const repoPath = target.slice(3);
    const kind = /\.[a-z0-9]+$/i.test(repoPath) ? "blob" : "tree";
    return `${github}/${kind}/main/${repoPath}${anchor}`;
  }
  const slug = pages.get(target);
  if (slug !== undefined) {
    return `${hrefOf(slug)}${anchor}`;
  }
  return `${github}/blob/main/docs/${target}${anchor}`;
}

function rewriteSrc(src: string, file: string): string {
  if (/^[a-z]+:/i.test(src)) {
    return src;
  }
  const target = posix.normalize(posix.join(posix.dirname(file), src));
  if (target.startsWith("media/")) {
    return `/doc-media/${target.slice("media/".length)}`;
  }
  return `${github}/raw/main/docs/${target}`;
}

function addClass(node: Element, name: string) {
  const current = node.properties.className;
  const list = Array.isArray(current) ? current.map(String) : current ? [String(current)] : [];
  node.properties.className = [...list, name];
}

// Takes the "# Title" and the paragraph straight after it off the page, for the page header.
function takeHeader(tree: MdastRoot): { heading: string; description: string } {
  let heading = "";
  let description = "";
  const first = tree.children[0];
  if (first?.type === "heading" && first.depth === 1) {
    heading = first.children.map(textOf).join("");
    tree.children.shift();
    const next = tree.children[0];
    if (next?.type === "paragraph") {
      description = next.children.map(textOf).join("");
      tree.children.shift();
    }
  }
  return { heading, description };
}

function textOf(node: RootContent): string {
  if ("value" in node && typeof node.value === "string") {
    return node.value;
  }
  if ("children" in node) {
    return (node.children as RootContent[]).map(textOf).join("");
  }
  return "";
}

async function render(file: string) {
  const source = read(file);
  const pages = new Map(allPages().map(({ page }) => [page.file, page.slug]));
  const processor = unified().use(remarkParse).use(remarkGfm);
  const mdast = processor.runSync(processor.parse(source)) as MdastRoot;
  const header = takeHeader(mdast);

  const hast = (await unified().use(remarkRehype).run(mdast)) as HastRoot;
  const slugger = new GithubSlugger();
  const toc: TocEntry[] = [];
  const shiki = await getHighlighter();

  visit(hast, "element", (node, index, parent) => {
    if (node.tagName === "h2" || node.tagName === "h3") {
      const text = toString(node);
      const id = slugger.slug(text);
      node.properties.id = id;
      toc.push({ id, text, depth: node.tagName === "h2" ? 2 : 3 });
      node.children.unshift({
        type: "element",
        tagName: "a",
        properties: { className: ["hash"], href: `#${id}`, ariaHidden: "true", tabIndex: -1 },
        children: [{ type: "text", value: "#" }],
      });
      return "skip";
    }
    if (node.tagName === "a" && typeof node.properties.href === "string") {
      node.properties.href = rewriteHref(node.properties.href, file, pages);
      addClass(node, "in");
      if (String(node.properties.href).startsWith("http")) {
        node.properties.target = "_blank";
        node.properties.rel = ["noreferrer"];
      }
    }
    if (node.tagName === "img" && typeof node.properties.src === "string") {
      node.properties.src = rewriteSrc(node.properties.src, file);
      node.properties.loading = "lazy";
    }
    if (node.tagName === "table" && parent && index !== undefined) {
      addClass(node, "tbl");
      parent.children[index] = {
        type: "element",
        tagName: "div",
        properties: { className: ["tblwrap"] },
        children: [node],
      };
      // Not "skip": the walk still goes into the table, so the links in its cells are rewritten too.
      return;
    }
    if (node.tagName === "pre" && parent && index !== undefined) {
      const code = node.children.find((child): child is Element => child.type === "element" && child.tagName === "code");
      if (!code) {
        return;
      }
      const classes = Array.isArray(code.properties.className) ? code.properties.className.map(String) : [];
      const fence = classes.find((name) => name.startsWith("language-"))?.slice("language-".length) ?? "";
      const text = toString(code).replace(/\n$/, "");
      const known = languages[fence];
      const label = known?.label ?? (shellCommand.test(text) ? "Terminal" : "Text");
      let pre: ElementContent = { type: "element", tagName: "pre", properties: {}, children: [{ type: "text", value: text }] };
      if (known) {
        const highlighted = shiki.codeToHast(text, { lang: known.lang, theme: "super" });
        const shikiPre = highlighted.children[0];
        if (shikiPre?.type === "element") {
          shikiPre.properties = {};
          pre = shikiPre;
        }
      }
      parent.children[index] = {
        type: "element",
        tagName: "div",
        properties: { className: ["cg"] },
        children: [
          {
            type: "element",
            tagName: "div",
            properties: { className: ["tabs"] },
            children: [
              { type: "element", tagName: "span", properties: { className: ["lbl"] }, children: [{ type: "text", value: label }] },
              copyButton(),
            ],
          },
          pre,
        ],
      };
      return "skip";
    }
  });

  const html = unified().use(rehypeStringify).stringify(hast);
  return { ...header, html, toc };
}

const pageCache = new Map<string, Promise<DocPage | undefined>>();

export function getPage(slug: string): Promise<DocPage | undefined> {
  let page = pageCache.get(slug);
  if (!page) {
    page = loadPage(slug);
    pageCache.set(slug, page);
  }
  return page;
}

async function loadPage(slug: string): Promise<DocPage | undefined> {
  const pages = allPages();
  const index = pages.findIndex(({ page }) => page.slug === slug);
  if (index < 0) {
    return undefined;
  }
  const { page, section } = pages[index];
  const rendered = await render(page.file);
  return {
    ...page,
    ...rendered,
    heading: rendered.heading || page.title,
    description: rendered.description || page.summary,
    section,
    previous: pages[index - 1]?.page,
    next: pages[index + 1]?.page,
    markdownUrl: `/md/${page.file}`,
    editUrl: `${github}/edit/main/docs/${page.file}`,
  };
}

// Every page and every heading in it, for the search dialog.
export async function getSearchIndex(): Promise<SearchEntry[]> {
  const entries: SearchEntry[] = [];
  for (const { page, section } of allPages()) {
    const doc = await getPage(page.slug);
    entries.push({ title: page.title, where: section, href: hrefOf(page.slug) });
    for (const entry of doc?.toc ?? []) {
      entries.push({ title: entry.text, where: page.title, href: `${hrefOf(page.slug)}#${entry.id}` });
    }
  }
  return entries;
}
