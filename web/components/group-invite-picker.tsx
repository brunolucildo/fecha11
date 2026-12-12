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
      className="flex flex-col gap-2"
      data-testid="criar-partida-groups"
    >
      <legend className="text-sm font-semibold">
        Convidar uma turma (opcional)
      </legend>
      <p className="text-sm text-muted-foreground">
        Cada membro recebe uma vaga na próxima data, respeitando a aprovação da
        partida, e pode cancelar depois.
      </p>
      {groups.map((group) => (
        <label key={group.id} className="flex items-center gap-2 text-sm">
          <input
            type="checkbox"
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
