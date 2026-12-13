"use client";

import type { GroupSummary } from "@/lib/groups";

/**
 * Escolha de grupos a convidar na criação da partida (spec 0025, R1). Recebe os
 * grupos de que o usuário é membro; sem nenhum, não mostra nada — a ausência da
 * opção não é um erro.
 */
export function GroupInvitePicker({
  groups,
  selected,
  onChange,
  disabled = false,
}: {
  groups: GroupSummary[];
  selected: string[];
  onChange: (groupIds: string[]) => void;
  disabled?: boolean;
}) {
  if (groups.length === 0) {
    return null;
  }

  return (
    <fieldset
      className="flex min-w-0 flex-col gap-3 rounded-xl border border-border bg-card p-5 md:p-6"
      data-testid="criar-partida-groups"
    >
      <legend className="headline float-left mb-3 w-full p-0 text-2xl">
        Convidar uma turma (opcional)
      </legend>
      <p className="clear-both text-sm leading-relaxed text-muted-foreground">
        Cada membro recebe uma vaga na próxima data, respeitando a aprovação da
        partida, e pode cancelar depois.
      </p>
      {groups.map((group) => (
        <label
          key={group.id}
          className="flex min-h-12 items-center gap-3 rounded-xl border border-border bg-surface px-4 text-[15px] font-medium"
        >
          <input
            type="checkbox"
            className="size-5 accent-primary"
            disabled={disabled}
            checked={selected.includes(group.id)}
            onChange={(event) =>
              onChange(
                event.target.checked
                  ? [...selected, group.id]
                  : selected.filter((id) => id !== group.id),
              )
            }
            data-testid={`criar-partida-group-${group.id}`}
          />
          {group.name}
        </label>
      ))}
    </fieldset>
  );
}
