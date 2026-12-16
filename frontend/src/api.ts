export interface User { id: string; username: string; email: string; role: string }
export interface Session { token: string; expiresAt: string; user: User }
export interface Category { id: number; name: string; description: string; questionCount: number }
export interface Stats { players: number; questions: number; gamesPlayed: number; activeRooms: number }
export interface Leader { userId: string; username: string; totalPoints: number; gamesPlayed: number; wins: number }
export interface HistoryItem { code: string; categoryName: string; status: string; score: number; createdAt: string; finishedAt: string | null; players: number; won: boolean }
export interface Player { userId: string; username: string; score: number; hasAnswered: boolean }
export interface Room {
  code: string; hostId: string; status: 'Lobby' | 'Question' | 'Reveal' | 'Finished';
  categoryName: string; round: number; totalRounds: number; secondsPerQuestion: number;
  deadline: string | null; serverTime: string; selectedOption: number | null; players: Player[];
  question: { text: string; options: string[]; difficulty: string; correctIndex: number | null; explanation: string | null } | null;
}
export interface AdminQuestion { id: number; categoryId: number; text: string; options: string[]; correctIndex: number; difficulty: string; explanation: string; hint: string }
export interface Hint { round: number; excludedOption: number; text: string; fallback: boolean; mode: string; requestId: string }

export function readSession(): Session | null {
  const stored = sessionStorage.getItem('gameverse-session');
  if (!stored) return null;
  try {
    const parsed: Session = JSON.parse(stored);
    if (parsed.token && parsed.user?.id && Date.parse(parsed.expiresAt) > Date.now()) return parsed;
    sessionStorage.removeItem('gameverse-session');
  } catch (error) {
    console.warn('Discarding invalid saved session', error);
    sessionStorage.removeItem('gameverse-session');
  }
  return null;
}

export async function api<T>(path: string, token?: string, method = 'GET', body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await fetch(`/api${path}`, {
    signal,
    method, headers: { ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}), ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) {
    let message = response.status === 401 ? 'Please sign in again. Your session may have expired.'
      : response.status === 403 ? 'You do not have permission to perform this action.' : `Request failed (${response.status}).`;
    const text = await response.text();
    if (text) {
      try { const data = JSON.parse(text); if (typeof data.detail === 'string') message = data.detail; }
      catch { console.error('API returned a non-JSON error', response.status); }
    }
    const requestId = response.headers.get('X-Request-Id');
    throw new Error(requestId ? `${message} (Request ID: ${requestId})` : message);
  }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

export function errorMessage(error: unknown) { return error instanceof Error ? error.message : 'Something went wrong. Please retry.' }
