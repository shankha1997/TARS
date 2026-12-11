/** Client-side mirror of the backend route matcher (ModuleRepository.RouteMatches). */
export function normalizePath(p: string | null | undefined): string {
  let path = (p ?? '/').trim();
  try {
    if (/^https?:\/\//i.test(path)) { const u = new URL(path); path = u.pathname + u.hash; }
  } catch { /* keep raw */ }
  const hash = path.indexOf('#/');
  if (hash >= 0) path = path.slice(hash + 1);
  const cut = path.search(/[?;#]/);
  if (cut >= 0) path = path.slice(0, cut);
  return ('/' + path.replace(/^\/+|\/+$/g, '')).toLowerCase();
}

export function routeMatches(pattern: string, path: string): boolean {
  const pat = normalizePath(pattern.replace(/(?<=\/):[^/]+/g, '*'));
  const escaped = pat.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*\*/g, '§§').replace(/\*/g, '[^/]+').replace(/§§/g, '.*');
  return new RegExp('^' + escaped + '(/.*)?$', 'i').test(normalizePath(path));
}
