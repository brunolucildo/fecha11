/**
 * Encerra a sessão e leva o usuário à home (`/`) — spec 0030, R7.
 *
 * Usa navegação completa (`window.location.assign`) em vez de `router.push`:
 * ao virar `anonymous`, as telas protegidas disparam `router.push("/login?
 * redirect=...")` e brigariam com a navegação para `/`. A recarga completa
 * descarta o estado do cliente e vence essa corrida.
 */
export async function logoutAndGoHome(
  logout: () => Promise<void>,
): Promise<void> {
  await logout();
  window.location.assign(new URL("/", window.location.origin));
}
