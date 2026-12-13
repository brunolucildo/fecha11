"use client";

import {
  Suspense,
  useCallback,
  useEffect,
  useRef,
  useState,
  type ChangeEvent,
  type FormEvent,
} from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import { apiFetch, getAccessToken } from "@/lib/session";
import { getCurrentLocation, roundCoordinate } from "@/lib/geolocation";
import { clearSearchLocation, setSearchLocation } from "@/lib/search-location";
import { MatchCard, type MatchListItem } from "@/components/match-card";
import {
  DEFAULT_MATCH_FILTERS,
  MatchFilters,
  type MatchFiltersValue,
} from "@/components/match-filters";
import { MatchMap, type MatchMapStatus } from "@/components/match-map";
import { MAP_ITEM_CAP, MAP_PAGE_SIZE } from "@/lib/match-pins";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Tela "Explorar partidas" (spec 0007, `.plans/0007-match-listing-plan.md`,
 * R1–R5; estendida pela spec 0008,
 * `.plans/0008-location-discovery-filters-plan.md`, Fatia 2a, R1/R2/R4/R11
 * `distance`/R13). Pública desde a spec 0031: o anônimo vê a lista (sem
 * coordenadas nem "Minha turma"; no lugar do mapa, um convite a entrar). Se um
 * logado perde a sessão (renovação falha após `401`), a chamada é refeita uma
 * vez sem token, como anônimo.
 *
 * Consome `GET /api/v1/matches?page=N[&lat=&lng=&radiusKm=&sortBy=]` via
 * `apiFetch` (caminho relativo, encaminhado pelo rewrite já existente em
 * `next.config.ts`). Os itens já vêm filtrados e ordenados pelo back — o
 * front só exibe na ordem recebida, nunca reordena.
 *
 * **Localização (0008, Fatia 2a):** a geolocalização do navegador é
 * disparada ao montar a tela, em paralelo com a 1ª página (R13 — a tela abre
 * exatamente como em 0007 enquanto a geolocalização ainda não respondeu).
 * Quando ela resolve com sucesso, a coordenada é arredondada a 3 casas
 * decimais (PII em trânsito, ver `SECURITY.md`) e aplicada como localização
 * de referência (raio default 10 km). A busca manual por endereço (`POST
 * /api/v1/matches/search-location`) fica sempre visível e segue o mesmo
 * fluxo dali em diante — com destaque maior quando a geolocalização for
 * negada/indisponível.
 *
 * **Corrida (ordenação):** se o usuário já tiver escolhido manualmente uma
 * ordenação antes de a geolocalização (ou a busca manual) resolver, essa
 * escolha nunca é sobrescrita — só a localização/raio são aplicados
 * automaticamente; "Mais próximas" só vira o default automático se o usuário
 * ainda não tiver mexido no seletor de ordenação nesta sessão de tela
 * (`userHasChosenSortRef`).
 *
 * **Respostas fora de ordem:** qualquer mudança que dispare uma nova busca
 * (raio, ordenação, localização resolvendo, "Carregar mais") aborta a busca
 * anterior ainda em voo (`AbortController`) e descarta sua resposta via um
 * contador de id de requisição — uma resposta antiga nunca sobrescreve uma
 * mais nova.
 *
 * **Filtros (0008, Fatia 2b):** painel `MatchFilters`
 * (`components/match-filters.tsx`) cobre categoria, nível, faixa etária,
 * preço, vaga, data, dia da semana e horário (R5–R10/R12) — controlado por
 * este componente (`filters`/`handleFiltersChange`), nunca lê/altera
 * localização/raio/ordenação. "Limpar filtros" (`handleClearFilters`) reseta
 * os filtros desta fatia, o raio para o default (10 km) e a ordenação para
 * "Mais próximas" (`Distance`) quando há localização conhecida, senão
 * "Em breve" (`Soon`) — **preserva** só a localização de referência conhecida
 * (lat/lng), nunca a descarta (plano, "Decisões e premissas", semântica
 * corrigida: não é "limpar tudo"). `filtersRef` espelha `filters`
 * pelo mesmo motivo de `sortByRef`/`locationKindRef`: ler o valor mais atual
 * dentro do callback assíncrono de geolocalização/busca manual, que não deve
 * descartar um filtro que o usuário já tenha aplicado enquanto a localização
 * ainda estava em voo.
 *
 * Trocar localização/raio/ordenação/filtro sempre reinicia a paginação a
 * partir da página 1 (nunca é tratada como "carregar mais").
 *
 * "Carregar mais" acrescenta a próxima página aos itens já carregados
 * (nunca substitui a lista). Falha na primeira página é um erro de tela
 * cheia; falha ao carregar uma página seguinte preserva os itens já
 * exibidos e mostra um erro só abaixo do último item (os dois nunca se
 * confundem porque `page` só avança quando a busca anterior tiver sucesso —
 * uma nova tentativa de "carregar mais" sempre repete a mesma página que
 * falhou).
 */

type ListMatchesResponse = {
  items: MatchListItem[];
  page: number;
  pageSize: number;
  totalCount: number;
  hasNextPage: boolean;
};

// Spec 0016: o mapa é uma visão dentro de `/explorar` (`?view=mapa`).
type ExplorarView = "lista" | "mapa";

type MapPinsState = {
  status: MatchMapStatus;
  items: MatchListItem[];
  totalCount: number;
  partialError: boolean;
  truncated: boolean;
  /** Próxima página a buscar (retry parcial retoma daqui). */
  nextPage: number;
};

const INITIAL_MAP_STATE: MapPinsState = {
  status: "loading",
  items: [],
  totalCount: 0,
  partialError: false,
  truncated: false,
  nextPage: 1,
};

const MAP_MAX_PAGES = MAP_ITEM_CAP / MAP_PAGE_SIZE;

type LoadMoreState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "error"; rateLimited?: boolean };

type PageState =
  | { kind: "loading" }
  | { kind: "error"; rateLimited: boolean }
  | {
      kind: "loaded";
      items: MatchListItem[];
      page: number;
      hasNextPage: boolean;
      loadMore: LoadMoreState;
    };

// R11 (`MatchSortOrder`): nome exato do enum do back (PascalCase) — as 4
// ordenações completas (fatia 2b): "Em breve" (default, R13), "Mais
// próximas" (`distance`), "Mais recentes" (`recent`) e "Mais vagas
// disponíveis" (`availability`).
type SortOption = "Soon" | "Distance" | "Recent" | "Availability";

type LocationState =
  | { kind: "unresolved" }
  | { kind: "denied" }
  | { kind: "unavailable" }
  | { kind: "known"; latitude: number; longitude: number };

type AddressSearchState =
  { kind: "idle" } | { kind: "loading" } | { kind: "error"; message: string };

const DEFAULT_RADIUS_KM = 10;
const RADIUS_OPTIONS_KM = [5, 10, 20, 30, 50] as const;

const LOAD_ERROR_MESSAGE =
  "Não foi possível carregar as partidas agora. Tente novamente.";

const MAP_INVITE_LOGIN_HREF = `/login?redirect=${encodeURIComponent("/explorar?view=mapa")}`;

// Vazio (0008, "Fluxos e estados"): a sugestão de "ampliar o raio" só faz
// sentido quando há localização de referência conhecida; sem ela, só
// "remover filtros" é acionável — por isso o texto é condicionado, não um
// único `EMPTY_MESSAGE` fixo (diferente de 0007).
const EMPTY_MESSAGE_WITH_LOCATION =
  "Nenhuma partida encontrada. Tente ampliar o raio ou remover alguns filtros.";
const EMPTY_MESSAGE_WITHOUT_LOCATION =
  "Nenhuma partida encontrada. Tente remover alguns filtros.";

const LOCATION_DENIED_OR_UNAVAILABLE_MESSAGE =
  "Não foi possível obter sua localização. Busque por um endereço.";
const LOCATION_UNRESOLVED_HINT_MESSAGE = "Buscar partidas perto de um endereço";

const ADDRESS_NOT_FOUND_MESSAGE =
  "Endereço não encontrado. Tente ser mais específico.";
const GEOCODING_UNAVAILABLE_MESSAGE =
  "Serviço de busca de endereço indisponível no momento. Tente novamente.";
const RATE_LIMITED_MESSAGE =
  "Muitas buscas em pouco tempo. Aguarde um instante e tente de novo.";
const GENERIC_SEARCH_ERROR_MESSAGE =
  "Não foi possível buscar esse endereço agora. Tente novamente.";

/**
 * `apiFetch` com queda para anônimo: se a renovação da sessão falhou após um
 * `401`, o token já foi descartado e a mesma chamada é refeita uma vez sem
 * `Authorization` (a listagem e a busca de endereço aceitam anônimo).
 * `onSessionLost` avisa o `AuthProvider` para a tela passar a se comportar
 * como anônima (sem "Minha turma", mapa vira convite).
 */
async function apiFetchOrAnonymous(
  path: string,
  options: RequestInit = {},
  onSessionLost?: () => void,
): Promise<Response> {
  const response = await apiFetch(path, options);
  if (response.status === 401 && getAccessToken() === null) {
    onSessionLost?.();
    return apiFetch(path, options);
  }
  return response;
}

function buildMatchesQuery(opts: {
  page: number;
  latitude: number | null;
  longitude: number | null;
  radiusKm: number;
  sortBy: SortOption;
  filters: MatchFiltersValue;
}): string {
  const params = new URLSearchParams();
  params.set("page", String(opts.page));

  if (opts.latitude !== null && opts.longitude !== null) {
    params.set("lat", String(opts.latitude));
    params.set("lng", String(opts.longitude));
    params.set("radiusKm", String(opts.radiusKm));
  }

  // Filtros não geográficos (0008, Fatia 2b, R5–R10) — cada um omitido
  // quando ausente/default, mesmo princípio de `sortBy` abaixo (mantém a
  // chamada inicial, sem nenhum filtro ativo, idêntica à de 0007/Fatia 2a).
  if (opts.filters.sportCategoryIds.length > 0) {
    params.set("sportCategoryId", opts.filters.sportCategoryIds.join(","));
  }
  if (opts.filters.competitionLevelIds.length > 0) {
    params.set(
      "competitionLevelId",
      opts.filters.competitionLevelIds.join(","),
    );
  }
  if (opts.filters.minAge.trim() !== "") {
    params.set("minAge", opts.filters.minAge.trim());
  }
  if (opts.filters.maxAge.trim() !== "") {
    params.set("maxAge", opts.filters.maxAge.trim());
  }
  if (opts.filters.isFree) {
    params.set("isFree", "true");
  }
  if (opts.filters.hasAvailableSlots) {
    params.set("hasAvailableSlots", "true");
  }
  if (opts.filters.fromMyGroups) {
    params.set("fromMyGroups", "true");
  }
  if (opts.filters.startsOnDate !== "") {
    params.set("startsOnDate", opts.filters.startsOnDate);
  }
  if (opts.filters.dayOfWeek !== "") {
    params.set("dayOfWeek", opts.filters.dayOfWeek);
  }
  if (opts.filters.timeOfDay !== "") {
    params.set("timeOfDay", opts.filters.timeOfDay);
  }

  // Omitido quando é o default ("Soon") — mantém a chamada inicial (sem
  // localização conhecida, R13) idêntica à de 0007.
  if (opts.sortBy !== "Soon") {
    params.set("sortBy", opts.sortBy);
  }

  return params.toString();
}

export default function ExplorarPage() {
  return (
    <Suspense>
      <ExplorarContent />
    </Suspense>
  );
}

function ExplorarContent() {
  const router = useRouter();
  const auth = useAuth();
  const { markAnonymous } = auth;
  const searchParams = useSearchParams();

  // Ausente ou inválido => Lista. Derivada da URL (não de estado inicial): na
  // hidratação de uma página pré-renderizada `useSearchParams` ainda pode vir
  // vazio, e só depois traz `?view=mapa`. `viewOverride` cobre o intervalo
  // entre o clique no toggle e a URL refletir `router.replace`.
  const urlView: ExplorarView =
    searchParams.get("view") === "mapa" ? "mapa" : "lista";
  const [viewOverride, setViewOverride] = useState<ExplorarView | null>(null);
  const view = viewOverride ?? urlView;
  const [mapEverOpened, setMapEverOpened] = useState(false);
  const mapOpened = mapEverOpened || view === "mapa";
  const [mapState, setMapState] = useState<MapPinsState>(INITIAL_MAP_STATE);
  const viewRef = useRef<ExplorarView>(view);
  useEffect(() => {
    viewRef.current = view;
  }, [view]);
  // A lista não busca enquanto a visão é Mapa; ao voltar, refaz se mudou algo.
  const listStaleRef = useRef(false);
  // Refs próprias do carregador do mapa (D6): nunca compartilhadas com a lista.
  const mapRequestIdRef = useRef(0);
  const mapAbortRef = useRef<AbortController | null>(null);

  const [state, setState] = useState<PageState>({ kind: "loading" });
  const [location, setLocation] = useState<LocationState>({
    kind: "unresolved",
  });
  const [radiusKm, setRadiusKm] = useState<number>(DEFAULT_RADIUS_KM);
  const [sortBy, setSortBy] = useState<SortOption>("Soon");
  const [filters, setFilters] = useState<MatchFiltersValue>(
    DEFAULT_MATCH_FILTERS,
  );
  const [addressInput, setAddressInput] = useState("");
  const [addressSearch, setAddressSearch] = useState<AddressSearchState>({
    kind: "idle",
  });

  // Descarta respostas fora de ordem: só a busca mais recente (maior
  // `requestId`) tem permissão de atualizar `state`; a anterior, se ainda em
  // voo, é abortada (`AbortController`) quando uma nova começa.
  const requestIdRef = useRef(0);
  const abortControllerRef = useRef<AbortController | null>(null);

  // Espelham `location`/`sortBy` para uso dentro do efeito de montagem (que
  // roda uma única vez) e do callback da geolocalização — ambos precisam do
  // valor mais atual no momento em que a geolocalização resolver, não do
  // valor capturado no instante em que o efeito foi registrado.
  const locationKindRef = useRef<LocationState["kind"]>("unresolved");
  const sortByRef = useRef<SortOption>("Soon");
  const userHasChosenSortRef = useRef(false);
  const filtersRef = useRef<MatchFiltersValue>(DEFAULT_MATCH_FILTERS);

  const performSearch = useCallback(
    (opts: {
      page: number;
      latitude: number | null;
      longitude: number | null;
      radiusKm: number;
      sortBy: SortOption;
      filters: MatchFiltersValue;
      append: boolean;
    }) => {
      if (viewRef.current === "mapa" && !opts.append) {
        listStaleRef.current = true;
        return;
      }

      abortControllerRef.current?.abort();
      const controller = new AbortController();
      abortControllerRef.current = controller;
      const requestId = ++requestIdRef.current;

      // Adiada para uma microtask (em vez de síncrona): evita a violação de
      // "setState síncrono dentro de efeito" quando `performSearch` é
      // chamada diretamente do efeito de montagem — o indicador de
      // carregamento aparece de forma imperceptivelmente mais tardia, sem
      // mudar o comportamento observável (o estado inicial já é "loading").
      queueMicrotask(() => {
        if (requestId !== requestIdRef.current) {
          return;
        }

        if (opts.append) {
          setState((prev) =>
            prev.kind === "loaded"
              ? { ...prev, loadMore: { kind: "loading" } }
              : prev,
          );
        } else {
          setState({ kind: "loading" });
        }
      });

      const query = buildMatchesQuery(opts);

      apiFetchOrAnonymous(
        `/api/v1/matches?${query}`,
        { signal: controller.signal },
        markAnonymous,
      )
        .then(async (response) => {
          if (requestId !== requestIdRef.current) {
            return;
          }

          if (!response.ok) {
            if (opts.append) {
              setState((prev) =>
                prev.kind === "loaded"
                  ? {
                      ...prev,
                      loadMore: {
                        kind: "error",
                        rateLimited: response.status === 429,
                      },
                    }
                  : prev,
              );
            } else {
              setState({
                kind: "error",
                rateLimited: response.status === 429,
              });
            }
            return;
          }

          const data = (await response.json()) as ListMatchesResponse;

          setState((prev) => {
            if (opts.append && prev.kind === "loaded") {
              return {
                kind: "loaded",
                items: [...prev.items, ...data.items],
                page: data.page,
                hasNextPage: data.hasNextPage,
                loadMore: { kind: "idle" },
              };
            }

            return {
              kind: "loaded",
              items: data.items,
              page: data.page,
              hasNextPage: data.hasNextPage,
              loadMore: { kind: "idle" },
            };
          });
        })
        .catch((error: unknown) => {
          // Abort intencional (uma busca mais nova tomou a frente) nunca
          // vira um estado de erro visível.
          if (error instanceof DOMException && error.name === "AbortError") {
            return;
          }

          if (requestId !== requestIdRef.current) {
            return;
          }

          if (opts.append) {
            setState((prev) =>
              prev.kind === "loaded"
                ? { ...prev, loadMore: { kind: "error" } }
                : prev,
            );
          } else {
            setState({ kind: "error", rateLimited: false });
          }
        });
    },
    [markAnonymous],
  );

  const updateLocationState = useCallback((next: LocationState) => {
    locationKindRef.current = next.kind;
    setLocation(next);
  }, []);

  const chooseSort = useCallback((value: SortOption, userChosen: boolean) => {
    sortByRef.current = value;
    if (userChosen) {
      userHasChosenSortRef.current = true;
    }
    setSortBy(value);
  }, []);

  const updateFilters = useCallback((next: MatchFiltersValue) => {
    filtersRef.current = next;
    setFilters(next);
  }, []);

  // Só "pronto/não pronto": a troca authenticated -> anonymous (sessão perdida,
  // `markAnonymous`) não deve refazer a busca inicial nem a geolocalização.
  const authReady = auth.status !== "loading";

  useEffect(() => {
    if (!authReady) {
      return;
    }

    // Primeira página, sem esperar a geolocalização — estado inicial (R13).
    performSearch({
      page: 1,
      latitude: null,
      longitude: null,
      radiusKm: DEFAULT_RADIUS_KM,
      sortBy: "Soon",
      filters: filtersRef.current,
      append: false,
    });

    // Disparado em paralelo (não em sequência) com a busca acima.
    getCurrentLocation().then((outcome) => {
      if (outcome.kind === "granted") {
        if (locationKindRef.current === "known") {
          // A busca manual já resolveu uma localização enquanto a
          // geolocalização ainda estava em voo — não sobrescreve uma
          // escolha explícita do usuário com o resultado tardio do GPS.
          return;
        }

        const latitude = roundCoordinate(outcome.latitude);
        const longitude = roundCoordinate(outcome.longitude);

        updateLocationState({ kind: "known", latitude, longitude });

        const sortToUse = userHasChosenSortRef.current
          ? sortByRef.current
          : "Distance";
        if (!userHasChosenSortRef.current) {
          chooseSort("Distance", false);
        }

        performSearch({
          page: 1,
          latitude,
          longitude,
          radiusKm: DEFAULT_RADIUS_KM,
          sortBy: sortToUse,
          filters: filtersRef.current,
          append: false,
        });
        return;
      }

      if (locationKindRef.current === "known") {
        // Mesma proteção acima, para o caminho de negação/indisponibilidade.
        return;
      }

      updateLocationState({ kind: outcome.kind });
    });
  }, [authReady, performSearch, updateLocationState, chooseSort]);

  function handleRetryFirstPage() {
    performSearch({
      page: 1,
      latitude: location.kind === "known" ? location.latitude : null,
      longitude: location.kind === "known" ? location.longitude : null,
      radiusKm,
      sortBy,
      filters,
      append: false,
    });
  }

  // Spec 0009 (P4): publica a localização de referência (já arredondada a 3
  // casas) numa variável de módulo em memória para o detalhe da partida
  // calcular a distância na navegação client-side; limpa quando deixa de
  // haver localização conhecida. Nunca em storage nem na URL.
  useEffect(() => {
    if (location.kind === "known") {
      setSearchLocation({
        latitude: location.latitude,
        longitude: location.longitude,
      });
    } else {
      clearSearchLocation();
    }
  }, [location]);

  const loadMapPins = useCallback(
    async (opts: {
      latitude: number | null;
      longitude: number | null;
      radiusKm: number;
      sortBy: SortOption;
      filters: MatchFiltersValue;
      startPage: number;
      previous: MatchListItem[];
    }) => {
      mapAbortRef.current?.abort();
      const controller = new AbortController();
      mapAbortRef.current = controller;
      const requestId = ++mapRequestIdRef.current;
      const isStale = () => requestId !== mapRequestIdRef.current;

      queueMicrotask(() => {
        if (isStale()) {
          return;
        }
        setMapState((prev) =>
          opts.startPage === 1
            ? INITIAL_MAP_STATE
            : { ...prev, partialError: false },
        );
      });

      let items = opts.previous;
      let page = opts.startPage;

      while (page <= MAP_MAX_PAGES) {
        let data: ListMatchesResponse;
        try {
          const response = await apiFetch(
            `/api/v1/matches?${buildMatchesQuery({ ...opts, page })}`,
            { signal: controller.signal },
          );
          if (isStale()) {
            return;
          }
          if (!response.ok) {
            throw new Error("list failed");
          }
          data = (await response.json()) as ListMatchesResponse;
        } catch {
          if (isStale() || controller.signal.aborted) {
            return;
          }
          const failedPage = page;
          setMapState((prev) =>
            failedPage === 1
              ? { ...INITIAL_MAP_STATE, status: "error" }
              : { ...prev, partialError: true, nextPage: failedPage },
          );
          return;
        }

        if (isStale()) {
          return;
        }

        items = [...items, ...data.items];
        const more = data.hasNextPage && page < MAP_MAX_PAGES;
        setMapState({
          status: "ready",
          items,
          totalCount: data.totalCount,
          partialError: false,
          truncated: data.hasNextPage && !more,
          nextPage: page + 1,
        });

        if (!more) {
          return;
        }
        page += 1;
      }
    },
    [],
  );

  // Pins: recarrega quando a visão é Mapa e algum parâmetro de busca muda.
  const mapLatitude = location.kind === "known" ? location.latitude : null;
  const mapLongitude = location.kind === "known" ? location.longitude : null;
  useEffect(() => {
    if (auth.status !== "authenticated" || view !== "mapa") {
      return;
    }
    void loadMapPins({
      latitude: mapLatitude,
      longitude: mapLongitude,
      radiusKm,
      sortBy,
      filters,
      startPage: 1,
      previous: [],
    });
  }, [
    auth.status,
    view,
    mapLatitude,
    mapLongitude,
    radiusKm,
    sortBy,
    filters,
    loadMapPins,
  ]);

  // O mapa continua montado (oculto) ao alternar; ao reexibir, o MapLibre
  // precisa recalcular o tamanho do contêiner.
  useEffect(() => {
    if (view === "mapa") {
      window.dispatchEvent(new Event("resize"));
    }
  }, [view]);

  function handleViewChange(next: ExplorarView) {
    if (next === view) {
      return;
    }
    viewRef.current = next;
    setViewOverride(next);
    setMapEverOpened(true);
    router.replace(next === "mapa" ? "/explorar?view=mapa" : "/explorar");

    if (next === "mapa") {
      return;
    }

    mapAbortRef.current?.abort();
    mapRequestIdRef.current += 1;
    if (listStaleRef.current) {
      listStaleRef.current = false;
      performSearch({
        page: 1,
        latitude: location.kind === "known" ? location.latitude : null,
        longitude: location.kind === "known" ? location.longitude : null,
        radiusKm,
        sortBy,
        filters,
        append: false,
      });
    }
  }

  function handleRetryMap() {
    void loadMapPins({
      latitude: mapLatitude,
      longitude: mapLongitude,
      radiusKm,
      sortBy,
      filters,
      startPage: 1,
      previous: [],
    });
  }

  function handleRetryMapPartial() {
    void loadMapPins({
      latitude: mapLatitude,
      longitude: mapLongitude,
      radiusKm,
      sortBy,
      filters,
      startPage: mapState.nextPage,
      previous: mapState.items,
    });
  }

  function handleLoadMore() {
    if (state.kind !== "loaded") {
      return;
    }

    performSearch({
      page: state.page + 1,
      latitude: location.kind === "known" ? location.latitude : null,
      longitude: location.kind === "known" ? location.longitude : null,
      radiusKm,
      sortBy,
      filters,
      append: true,
    });
  }

  function handleRadiusChange(event: ChangeEvent<HTMLSelectElement>) {
    const value = Number(event.target.value);
    setRadiusKm(value);

    if (location.kind !== "known") {
      return;
    }

    performSearch({
      page: 1,
      latitude: location.latitude,
      longitude: location.longitude,
      radiusKm: value,
      sortBy,
      filters,
      append: false,
    });
  }

  function handleSortChange(event: ChangeEvent<HTMLSelectElement>) {
    const value = event.target.value as SortOption;
    chooseSort(value, true);

    performSearch({
      page: 1,
      latitude: location.kind === "known" ? location.latitude : null,
      longitude: location.kind === "known" ? location.longitude : null,
      radiusKm,
      sortBy: value,
      filters,
      append: false,
    });
  }

  // 0008, Fatia 2b (R3/R5–R10/R12) — qualquer mudança no painel de filtros
  // reinicia a paginação a partir da página 1 (mesmo padrão de
  // raio/ordenação/localização já usado na fatia 2a).
  function handleFiltersChange(next: MatchFiltersValue) {
    updateFilters(next);

    performSearch({
      page: 1,
      latitude: location.kind === "known" ? location.latitude : null,
      longitude: location.kind === "known" ? location.longitude : null,
      radiusKm,
      sortBy,
      filters: next,
      append: false,
    });
  }

  // "Limpar filtros" (spec 0008, "Fluxos e estados" — "Cancelamento/retry"):
  // reseta categoria/nível/idade/preço/vaga/data/dia/horário, volta o raio
  // para o default (10 km) e a ordenação para "Mais próximas" quando há
  // localização conhecida, senão "Em breve" — mas **preserva** a localização
  // de referência conhecida (lat/lng), nunca a descarta. `chooseSort(...,
  // true)` marca como escolha explícita do usuário (evita que um resultado
  // tardio de geolocalização/busca manual ainda em voo sobrescreva esse
  // reset).
  function handleClearFilters() {
    updateFilters(DEFAULT_MATCH_FILTERS);
    setRadiusKm(DEFAULT_RADIUS_KM);

    const sortToUse = location.kind === "known" ? "Distance" : "Soon";
    chooseSort(sortToUse, true);

    performSearch({
      page: 1,
      latitude: location.kind === "known" ? location.latitude : null,
      longitude: location.kind === "known" ? location.longitude : null,
      radiusKm: DEFAULT_RADIUS_KM,
      sortBy: sortToUse,
      filters: DEFAULT_MATCH_FILTERS,
      append: false,
    });
  }

  function handleManualSearchSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    const trimmed = addressInput.trim();
    if (trimmed.length === 0) {
      return;
    }

    setAddressSearch({ kind: "loading" });

    apiFetchOrAnonymous(
      "/api/v1/matches/search-location",
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ address: trimmed }),
      },
      markAnonymous,
    )
      .then(async (response) => {
        if (response.ok) {
          const data = (await response.json()) as {
            latitude: number;
            longitude: number;
          };
          const latitude = roundCoordinate(data.latitude);
          const longitude = roundCoordinate(data.longitude);

          setAddressSearch({ kind: "idle" });
          updateLocationState({ kind: "known", latitude, longitude });
          setRadiusKm(DEFAULT_RADIUS_KM);

          const sortToUse = userHasChosenSortRef.current
            ? sortByRef.current
            : "Distance";
          if (!userHasChosenSortRef.current) {
            chooseSort("Distance", false);
          }

          performSearch({
            page: 1,
            latitude,
            longitude,
            radiusKm: DEFAULT_RADIUS_KM,
            sortBy: sortToUse,
            filters: filtersRef.current,
            append: false,
          });
          return;
        }

        if (response.status === 400) {
          setAddressSearch({
            kind: "error",
            message: ADDRESS_NOT_FOUND_MESSAGE,
          });
        } else if (response.status === 503) {
          setAddressSearch({
            kind: "error",
            message: GEOCODING_UNAVAILABLE_MESSAGE,
          });
        } else if (response.status === 429) {
          setAddressSearch({ kind: "error", message: RATE_LIMITED_MESSAGE });
        } else {
          setAddressSearch({
            kind: "error",
            message: GENERIC_SEARCH_ERROR_MESSAGE,
          });
        }
      })
      .catch(() => {
        setAddressSearch({
          kind: "error",
          message: GENERIC_SEARCH_ERROR_MESSAGE,
        });
      });
  }

  if (auth.status === "loading") {
    return (
      <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  const isAnonymous = auth.status === "anonymous";

  const locationHintMessage =
    location.kind === "denied" || location.kind === "unavailable"
      ? LOCATION_DENIED_OR_UNAVAILABLE_MESSAGE
      : location.kind === "unresolved"
        ? LOCATION_UNRESOLVED_HINT_MESSAGE
        : null;

  return (
    <main className="flex flex-1 flex-col items-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Explorar partidas
      </h1>

      {!isAnonymous && (
        <Link
          href="/minhas-partidas"
          data-testid="explorar-minhas-partidas-link"
          className="text-sm font-medium text-foreground underline underline-offset-4"
        >
          Minhas partidas
        </Link>
      )}

      <div className="flex w-full max-w-2xl flex-col gap-6">
        <section
          aria-label="Localização e ordenação"
          className="flex flex-col gap-3 rounded-lg border border-border bg-card p-4"
        >
          {locationHintMessage !== null && (
            <p
              data-testid="explorar-location-hint"
              className={
                location.kind === "denied" || location.kind === "unavailable"
                  ? "text-sm font-semibold text-foreground"
                  : "text-sm text-muted-foreground"
              }
            >
              {locationHintMessage}
            </p>
          )}

          <form
            onSubmit={handleManualSearchSubmit}
            className="flex flex-col gap-2 sm:flex-row sm:items-end"
          >
            <div className="flex flex-1 flex-col gap-1">
              <Label htmlFor="explorar-address">Buscar por endereço</Label>
              <Input
                id="explorar-address"
                name="address"
                placeholder="Rua, bairro ou cidade"
                value={addressInput}
                onChange={(event) => setAddressInput(event.target.value)}
                data-testid="explorar-address-input"
              />
            </div>
            <Button
              type="submit"
              disabled={addressSearch.kind === "loading"}
              data-testid="explorar-address-submit"
            >
              {addressSearch.kind === "loading" ? "Buscando…" : "Buscar"}
            </Button>
          </form>

          {addressSearch.kind === "error" && (
            <p
              role="alert"
              data-testid="explorar-address-error"
              className="text-sm font-medium text-[var(--color-danger)]"
            >
              {addressSearch.message}
            </p>
          )}

          <div className="flex flex-wrap items-center gap-4">
            {location.kind === "known" && (
              <div className="flex items-center gap-2">
                <Label htmlFor="explorar-radius">Raio</Label>
                <select
                  id="explorar-radius"
                  data-testid="explorar-radius-select"
                  value={radiusKm}
                  onChange={handleRadiusChange}
                  className="h-8 rounded-lg border border-input bg-transparent px-2 py-1 text-sm outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50"
                >
                  {RADIUS_OPTIONS_KM.map((km) => (
                    <option key={km} value={km}>
                      {km} km
                    </option>
                  ))}
                </select>
              </div>
            )}

            <div className="flex items-center gap-2">
              <Label htmlFor="explorar-sort">Ordenar por</Label>
              <select
                id="explorar-sort"
                data-testid="explorar-sort-select"
                value={sortBy}
                onChange={handleSortChange}
                className="h-8 rounded-lg border border-input bg-transparent px-2 py-1 text-sm outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50"
              >
                <option value="Soon">Em breve</option>
                <option value="Distance">Mais próximas</option>
                <option value="Recent">Mais recentes</option>
                <option value="Availability">Mais vagas disponíveis</option>
              </select>
            </div>
          </div>
        </section>

        <MatchFilters
          value={filters}
          onChange={handleFiltersChange}
          onClear={handleClearFilters}
          hideFromMyGroups={isAnonymous}
        />

        <div
          role="group"
          aria-label="Visão das partidas"
          className="flex gap-2"
        >
          {(["lista", "mapa"] as const).map((option) => (
            <Button
              key={option}
              type="button"
              variant={view === option ? "default" : "outline"}
              aria-pressed={view === option}
              data-testid={`explorar-view-${option}`}
              onClick={() => handleViewChange(option)}
            >
              {option === "lista" ? "Lista" : "Mapa"}
            </Button>
          ))}
        </div>

        {isAnonymous && view === "mapa" && (
          <div
            data-testid="explorar-mapa-convite"
            className="flex flex-col items-start gap-3 rounded-lg border border-border bg-card p-4 text-sm"
          >
            <p className="font-semibold text-foreground">
              Entre para ver o mapa
            </p>
            <p className="text-muted-foreground">
              O mapa mostra onde estão as partidas perto de você. Entre ou crie
              sua conta para abrir.
            </p>
            <Button asChild data-testid="explorar-mapa-convite-link">
              <Link href={MAP_INVITE_LOGIN_HREF}>Entrar</Link>
            </Button>
          </div>
        )}

        {!isAnonymous && mapOpened && (
          <div hidden={view !== "mapa"} data-testid="explorar-map-panel">
            <MatchMap
              items={mapState.items}
              status={mapState.status}
              partialError={mapState.partialError}
              totalCount={mapState.totalCount}
              truncated={mapState.truncated}
              reference={
                location.kind === "known"
                  ? {
                      latitude: location.latitude,
                      longitude: location.longitude,
                    }
                  : null
              }
              radiusKm={radiusKm}
              emptyMessage={
                location.kind === "known"
                  ? EMPTY_MESSAGE_WITH_LOCATION
                  : EMPTY_MESSAGE_WITHOUT_LOCATION
              }
              onRetry={handleRetryMap}
              onRetryPartial={handleRetryMapPartial}
              onBackToList={() => handleViewChange("lista")}
            />
          </div>
        )}

        {view === "lista" && state.kind === "loading" && (
          <p
            data-testid="explorar-loading"
            className="text-sm text-muted-foreground"
          >
            Carregando…
          </p>
        )}

        {view === "lista" && state.kind === "error" && (
          <div
            role="alert"
            data-testid="explorar-error"
            className="flex flex-col items-start gap-3 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            <p>
              {state.rateLimited ? RATE_LIMITED_MESSAGE : LOAD_ERROR_MESSAGE}
            </p>
            <Button
              type="button"
              variant="outline"
              onClick={handleRetryFirstPage}
              data-testid="explorar-retry"
            >
              Tentar de novo
            </Button>
          </div>
        )}

        {view === "lista" &&
          state.kind === "loaded" &&
          state.items.length === 0 && (
            <div
              data-testid="explorar-empty"
              className="flex flex-col items-start gap-3 text-sm text-muted-foreground"
            >
              <p>
                {location.kind === "known"
                  ? EMPTY_MESSAGE_WITH_LOCATION
                  : EMPTY_MESSAGE_WITHOUT_LOCATION}
              </p>
              <Button
                type="button"
                variant="outline"
                onClick={handleClearFilters}
                data-testid="explorar-empty-clear"
              >
                Limpar filtros
              </Button>
            </div>
          )}

        {view === "lista" &&
          state.kind === "loaded" &&
          state.items.length > 0 && (
            <>
              <div data-testid="explorar-list" className="flex flex-col gap-4">
                {state.items.map((item) => (
                  <MatchCard key={item.occurrenceId} item={item} />
                ))}
              </div>

              {state.loadMore.kind === "error" && (
                <p
                  role="alert"
                  data-testid="carregar-mais-error"
                  className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
                >
                  {state.loadMore.rateLimited
                    ? RATE_LIMITED_MESSAGE
                    : LOAD_ERROR_MESSAGE}
                </p>
              )}

              {state.loadMore.kind === "error" && (
                <Button
                  type="button"
                  variant="outline"
                  onClick={handleLoadMore}
                  data-testid="carregar-mais-retry"
                >
                  Tentar de novo
                </Button>
              )}

              {state.hasNextPage && state.loadMore.kind !== "error" && (
                <Button
                  type="button"
                  variant="outline"
                  disabled={state.loadMore.kind === "loading"}
                  onClick={handleLoadMore}
                  data-testid="carregar-mais-button"
                >
                  {state.loadMore.kind === "loading"
                    ? "Carregando…"
                    : "Carregar mais"}
                </Button>
              )}
            </>
          )}
      </div>
    </main>
  );
}
