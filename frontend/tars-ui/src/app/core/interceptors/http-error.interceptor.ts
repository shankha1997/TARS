import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';
import { API_BASE_URL } from '../config/config';

/** Error carrying a human-readable message extracted from the API response. */
export class ApiError extends Error {
  constructor(message: string, readonly status: number) {
    super(message);
  }
}

export const httpErrorInterceptor: HttpInterceptorFn = (req, next) =>
  next(req).pipe(catchError((err: unknown) => throwError(() => toApiError(err))));

function toApiError(err: unknown): ApiError {
  if (!(err instanceof HttpErrorResponse)) {
    return new ApiError(err instanceof Error ? err.message : 'Unexpected error', 0);
  }
  if (err.status === 0) {
    return new ApiError(`Cannot reach the TARS API at ${API_BASE_URL}. Is the backend running?`, 0);
  }
  const body = err.error as
    | { error?: string; title?: string; detail?: string; errors?: Record<string, string[]> }
    | string
    | null;
  if (typeof body === 'string' && body.trim()) {
    return new ApiError(body.slice(0, 300), err.status);
  }
  if (body && typeof body === 'object') {
    if (body.error) return new ApiError(body.error, err.status);
    if (body.errors) {
      const first = Object.values(body.errors).flat()[0];
      if (first) return new ApiError(first, err.status);
    }
    if (body.detail) return new ApiError(body.detail, err.status);
    if (body.title) return new ApiError(body.title, err.status);
  }
  return new ApiError(`Request failed (${err.status} ${err.statusText})`, err.status);
}

export function errorMessage(err: unknown): string {
  if (err instanceof Error) return err.message;
  // Validation results pass their message as a plain string (Gemini, ElevenLabs, pgvector checks).
  return typeof err === 'string' && err.trim() ? err : 'Something went wrong';
}
