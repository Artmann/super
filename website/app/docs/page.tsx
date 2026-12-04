import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { DocView } from "@/components/docs/DocView";
import { getPage } from "@/lib/docs";

export const metadata: Metadata = {
  title: "Docs",
  description: "Every page in the Super docs, and what each one covers.",
};

export default async function DocsHome() {
  const page = await getPage("");
  if (!page) {
    notFound();
  }
  return <DocView page={page} />;
}
