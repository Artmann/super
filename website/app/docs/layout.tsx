import { DocsNav } from "@/components/docs/DocsNav";
import { DocsTabs } from "@/components/docs/DocsTabs";
import { SearchDialog } from "@/components/docs/SearchDialog";
import { getNav } from "@/lib/docs";

export default function DocsLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <main style={{ paddingBottom: 0 }}>
      <DocsTabs />
      <div className="docs">
        <DocsNav nav={getNav()} />
        {children}
      </div>
      <SearchDialog />
    </main>
  );
}
