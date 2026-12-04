import Link from "next/link";
import { CopyPage } from "@/components/docs/CopyPage";
import { Toc } from "@/components/docs/Toc";
import { type DocPage, hrefOf } from "@/lib/docs";

// One docs page: the article in the middle column and its table of contents on the right.
export function DocView({ page }: { page: DocPage }) {
  return (
    <>
      <article className="article">
        <div className="ahead">
          <div>
            <div className="crumb">{page.section}</div>
            <h1>{page.heading}</h1>
          </div>
          <CopyPage markdownUrl={page.markdownUrl} />
        </div>
        {page.description && <p className="desc">{page.description}</p>}
        <div dangerouslySetInnerHTML={{ __html: page.html }} />
        <div className="afoot">
          <a href={page.editUrl}>Edit this page on GitHub ↗</a>
        </div>
        <div className="pager">
          {page.previous ? (
            <Link href={hrefOf(page.previous.slug)}>
              <span>← Previous</span>
              {page.previous.title}
            </Link>
          ) : (
            <span />
          )}
          {page.next && (
            <Link href={hrefOf(page.next.slug)}>
              <span>Next →</span>
              {page.next.title}
            </Link>
          )}
        </div>
      </article>
      <Toc toc={page.toc} />
    </>
  );
}
