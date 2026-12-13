import type { Metadata } from "next";
import type { ReactNode } from "react";

// Spec 0031 (R11): a listagem é pública, mas não deve ser indexada.
export const metadata: Metadata = {
  robots: { index: false, follow: true },
};

export default function ExplorarLayout({ children }: { children: ReactNode }) {
  return children;
}
