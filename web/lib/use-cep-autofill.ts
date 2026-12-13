"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { cepDigits, formatCep, lookupCep } from "@/lib/cep";

export type CepStatus = "idle" | "loading" | "found" | "not-found" | "error";

export const CEP_STATUS_MESSAGES: Record<CepStatus, string> = {
  idle: "",
  loading: "Buscando endereço…",
  found: "Endereço preenchido pelo CEP.",
  "not-found": "CEP não encontrado. Preencha o endereço manualmente.",
  error: "Não foi possível buscar o endereço agora. Preencha manualmente.",
};

type Fields<K extends string> = {
  street: K;
  neighborhood?: K;
  city: K;
  state: K;
};

/**
 * Máscara de CEP + preenchimento do endereço pelo CEP (ViaCEP), para qualquer
 * formulário. `onZipChange(raw)` devolve o CEP já formatado (use como valor do
 * campo) e, ao completar 8 dígitos, busca rua, bairro, cidade e UF. Só preenche
 * campo vazio ou que ainda guarda o valor trazido pela busca anterior: o que a
 * pessoa digitou nunca é sobrescrito.
 */
export function useCepAutofill<K extends string>({
  values,
  fields,
  onFill,
}: {
  values: Partial<Record<K, string>>;
  fields: Fields<K>;
  onFill: (patch: Partial<Record<K, string>>) => void;
}) {
  const [status, setStatus] = useState<CepStatus>("idle");
  const abortRef = useRef<AbortController | null>(null);
  const filledRef = useRef<Partial<Record<K, string>>>({});
  const valuesRef = useRef(values);
  const onFillRef = useRef(onFill);
  const fieldsRef = useRef(fields);

  useEffect(() => {
    valuesRef.current = values;
    onFillRef.current = onFill;
    fieldsRef.current = fields;
  });

  useEffect(() => () => abortRef.current?.abort(), []);

  const onZipChange = useCallback((raw: string): string => {
    const formatted = formatCep(raw);

    abortRef.current?.abort();
    if (cepDigits(formatted).length !== 8) {
      setStatus("idle");
      return formatted;
    }

    const controller = new AbortController();
    abortRef.current = controller;
    setStatus("loading");
    void lookupCep(formatted, controller.signal).then((result) => {
      if (controller.signal.aborted) {
        return;
      }
      if (result.kind !== "found") {
        setStatus(result.kind);
        return;
      }

      const f = fieldsRef.current;
      const candidates: [K | undefined, string][] = [
        [f.street, result.address.street],
        [f.neighborhood, result.address.neighborhood],
        [f.city, result.address.city],
        [f.state, result.address.state],
      ];
      const patch: Partial<Record<K, string>> = {};
      for (const [key, value] of candidates) {
        if (!key || !value) {
          continue;
        }
        const current = valuesRef.current[key] ?? "";
        if (current === "" || current === filledRef.current[key]) {
          patch[key] = value;
          filledRef.current[key] = value;
        }
      }
      if (Object.keys(patch).length > 0) {
        onFillRef.current(patch);
      }
      setStatus("found");
    });

    return formatted;
  }, []);

  return { status, onZipChange };
}
