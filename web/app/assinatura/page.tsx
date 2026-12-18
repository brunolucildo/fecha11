import { Suspense } from "react";
import { SubscriptionView } from "./subscription-view";

export const metadata = {
  title: "Assinatura | Fecha11",
};

async function SubscriptionWithCheckout({
  searchParams,
}: {
  searchParams: Promise<{ checkout?: string | string[] }>;
}) {
  const { checkout } = await searchParams;
  return (
    <SubscriptionView
      checkout={Array.isArray(checkout) ? undefined : checkout}
    />
  );
}

export default function AssinaturaPage({
  searchParams,
}: {
  searchParams: Promise<{ checkout?: string | string[] }>;
}) {
  return (
    <Suspense fallback={null}>
      <SubscriptionWithCheckout searchParams={searchParams} />
    </Suspense>
  );
}
