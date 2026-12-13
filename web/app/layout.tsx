import { Suspense } from "react";
import type { Metadata } from "next";
import { Barlow_Condensed, Work_Sans } from "next/font/google";
import {
  AppBottomNav,
  AppBottomNavSkeleton,
  AppHeader,
  AppHeaderSkeleton,
} from "@/components/app-nav";
import { ThemeProvider } from "@/components/theme-provider";
import { AuthProvider } from "@/lib/auth-context";
import "./globals.css";

const barlowCondensed = Barlow_Condensed({
  variable: "--font-barlow-condensed",
  subsets: ["latin"],
  weight: ["500", "600", "700", "800"],
});

const workSans = Work_Sans({
  variable: "--font-work-sans",
  subsets: ["latin"],
  weight: ["400", "500", "600"],
});

export const metadata: Metadata = {
  title: "Fecha11",
  description: "Faltou jogador? A gente fecha o time.",
  manifest: "/manifest.json",
  icons: {
    icon: [
      { url: "/icon-192.png", sizes: "192x192", type: "image/png" },
      { url: "/icon-512.png", sizes: "512x512", type: "image/png" },
    ],
    apple: [{ url: "/apple-touch-icon.png" }],
  },
};

export default function RootLayout({ children }: LayoutProps<"/">) {
  return (
    <html
      lang="pt-BR"
      className={`${barlowCondensed.variable} ${workSans.variable} h-full`}
      suppressHydrationWarning
    >
      <body className="min-h-full flex flex-col font-sans antialiased">
        <ThemeProvider attribute="class" defaultTheme="system" enableSystem>
          <AuthProvider>
            <Suspense fallback={<AppHeaderSkeleton />}>
              <AppHeader />
            </Suspense>
            {/* Espaço para a barra inferior no celular (some nas telas sem barra) */}
            <div className="flex flex-1 flex-col max-md:has-[~[data-app-bottom-nav]]:pb-(--app-bottom-nav-h)">
              {children}
            </div>
            <Suspense fallback={<AppBottomNavSkeleton />}>
              <AppBottomNav />
            </Suspense>
          </AuthProvider>
        </ThemeProvider>
      </body>
    </html>
  );
}
