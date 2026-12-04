import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { DocView } from "@/components/docs/DocView";
import { getPage, getSlugs } from "@/lib/docs";

type Props = { params: Promise<{ slug: string[] }> };

export function generateStaticParams() {
  return getSlugs().map((slug) => ({ slug: slug.split("/") }));
}

export const dynamicParams = false;

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const page = await getPage((await params).slug.join("/"));
  return { title: page?.heading, description: page?.description };
}

export default async function DocPageRoute({ params }: Props) {
  const page = await getPage((await params).slug.join("/"));
  if (!page) {
    notFound();
  }
  return <DocView page={page} />;
}
