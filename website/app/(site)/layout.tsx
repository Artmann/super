import { Footer } from "@/components/Footer";

// Every page but the docs, which use the whole height for their sidebar and have no footer.
export default function SiteLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <>
      {children}
      <Footer />
    </>
  );
}
