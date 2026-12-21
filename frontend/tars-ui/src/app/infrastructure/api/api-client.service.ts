import { HttpClient, HttpEventType } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE_URL } from '../../core/config/config';

@Injectable({ providedIn: 'root' })
export class ApiClientService {
  private readonly http = inject(HttpClient);
  readonly base = API_BASE_URL;

  url(path: string): string {
    return `${this.base}/api${path}`;
  }

  get<T>(path: string): Promise<T> {
    return firstValueFrom(this.http.get<T>(this.url(path)));
  }

  post<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.post<T>(this.url(path), body));
  }

  put<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<T>(this.url(path), body));
  }

  patch<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.patch<T>(this.url(path), body));
  }

  del<T = void>(path: string): Promise<T> {
    return firstValueFrom(this.http.delete<T>(this.url(path)));
  }

  async postMultipartWithProgress<T>(
    path: string,
    form: FormData,
    onProgress?: (percent: number) => void
  ): Promise<T> {
    return await new Promise<T>((resolve, reject) => {
      this.http
        .post<T>(this.url(path), form, {
          reportUploadProgress: true,
          observe: 'events'
        })
        .subscribe({
          next: ev => {
            if (ev.type === HttpEventType.UploadProgress && ev.total) {
              onProgress?.(Math.min(100, Math.round((ev.loaded / ev.total) * 100)));
            } else if (ev.type === HttpEventType.Response && ev.body) {
              resolve(ev.body);
            }
          },
          error: err => reject(err)
        });
    });
  }
}
