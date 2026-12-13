import * as React from "react";
import Link from "next/link";
import { AlertCircle, CheckCircle2, type LucideIcon } from "lucide-react";
import { cn } from "@/lib/utils";
import { Input } from "@/components/ui/input";
import { PasswordInput } from "@/components/ui/password-input";
import { Label } from "@/components/ui/label";
import { PageShell, PageTitle } from "@/components/ui/page";

/**
 * Peças das telas de autenticação e conta (login, cadastro, redefinição...):
 * coluna estreita, título à esquerda, campos direto sobre o fundo.
 */

export function AuthPage({
  title,
  description,
  children,
}: {
  title: React.ReactNode;
  description?: React.ReactNode;
  children: React.ReactNode;
}) {
  return (
    <PageShell width="narrow" className="gap-8 md:pt-16">
      <PageTitle title={title} description={description} />
      {children}
    </PageShell>
  );
}

/** Campo com rótulo visível acima e `Input` h-12. */
export function FormField({
  id,
  label,
  className,
  ...props
}: React.ComponentProps<typeof Input> & { id: string; label: string }) {
  return (
    <div className={cn("flex flex-col gap-2", className)}>
      <Label htmlFor={id}>{label}</Label>
      {props.type === "password" ? (
        <PasswordInput id={id} {...props} />
      ) : (
        <Input id={id} {...props} />
      )}
    </div>
  );
}

/** Mensagem de erro do formulário: ícone + texto em `role="alert"`. */
export function FormAlert({
  children,
  className,
  ...props
}: React.ComponentProps<"div">) {
  return (
    <div
      role="alert"
      className={cn(
        "flex items-start gap-3 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger",
        className,
      )}
      {...props}
    >
      <AlertCircle aria-hidden="true" className="mt-0.5 size-[18px] shrink-0" />
      <div className="min-w-0 flex-1 leading-snug">{children}</div>
    </div>
  );
}

/** Mensagem de sucesso do formulário: ícone + texto em `role="status"`. */
export function FormNotice({
  children,
  className,
  ...props
}: React.ComponentProps<"div">) {
  return (
    <div
      role="status"
      aria-live="polite"
      className={cn(
        "flex items-start gap-3 rounded-xl bg-success-bg px-4 py-3 text-sm font-medium text-success",
        className,
      )}
      {...props}
    >
      <CheckCircle2
        aria-hidden="true"
        className="mt-0.5 size-[18px] shrink-0"
      />
      <div className="min-w-0 flex-1 leading-snug">{children}</div>
    </div>
  );
}

/** Lista de mensagens de validação dentro de `FormAlert`. */
export function MessageList({ messages }: { messages: string[] }) {
  if (messages.length === 1) {
    return <p>{messages[0]}</p>;
  }
  return (
    <ul className="list-disc space-y-1 pl-4">
      {messages.map((message) => (
        <li key={message}>{message}</li>
      ))}
    </ul>
  );
}

/** Círculo grande com ícone na cor semântica, para as telas de estado. */
export function StateBadge({
  icon: Icon,
  tone,
}: {
  icon: LucideIcon;
  tone: "success" | "danger" | "brand";
}) {
  return (
    <span
      aria-hidden="true"
      className={cn(
        "flex size-20 items-center justify-center rounded-full",
        tone === "success" && "bg-success-bg text-success",
        tone === "danger" && "bg-danger-bg text-danger",
        tone === "brand" && "bg-brand-band text-brand-lime",
      )}
    >
      <Icon className="size-9" strokeWidth={2.25} />
    </span>
  );
}

/** Link de ação secundária com alvo >= 44 px (nunca só sublinhado). */
export function AuthLinkButton({
  className,
  ...props
}: React.ComponentProps<typeof Link>) {
  return (
    <Link
      className={cn(
        "inline-flex h-11 items-center justify-center gap-2 rounded-full px-4 text-sm font-semibold text-primary outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50",
        className,
      )}
      {...props}
    />
  );
}
