import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { Fila, Sesion, Usuario } from './models';

const CLAVE_SESION = 'vulpex_erp_sesion';

@Injectable({ providedIn: 'root' })
export class ErpService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  readonly usuario = signal<Usuario | null>(this.leerUsuario());

  private leerUsuario(): Usuario | null {
    try {
      const crudo = localStorage.getItem(CLAVE_SESION);
      return crudo ? (JSON.parse(crudo) as Sesion).usuario : null;
    } catch {
      return null;
    }
  }

  token(): string | null {
    try {
      const crudo = localStorage.getItem(CLAVE_SESION);
      return crudo ? (JSON.parse(crudo) as Sesion).token : null;
    } catch {
      return null;
    }
  }

  login(usuario: string, password: string): Observable<Sesion> {
    return this.http.post<Sesion>('/api/auth/login', { usuario, password }).pipe(
      tap((sesion) => {
        localStorage.setItem(CLAVE_SESION, JSON.stringify(sesion));
        this.usuario.set(sesion.usuario);
      }),
    );
  }

  logout(): void {
    localStorage.removeItem(CLAVE_SESION);
    this.usuario.set(null);
    void this.router.navigate(['/login']);
  }

  puede(...roles: string[]): boolean {
    const actual = this.usuario();
    if (!actual) return false;
    return actual.rol === 'ADMINISTRADOR' || roles.includes(actual.rol);
  }

  get<T>(url: string, params?: Record<string, string | number | boolean | null | undefined>): Observable<T> {
    let httpParams = new HttpParams();
    if (params) {
      for (const [clave, valor] of Object.entries(params)) {
        if (valor !== null && valor !== undefined && valor !== '') httpParams = httpParams.set(clave, String(valor));
      }
    }
    return this.http.get<T>(url, { params: httpParams });
  }

  post<T>(url: string, body: unknown = {}): Observable<T> {
    return this.http.post<T>(url, body);
  }

  put<T>(url: string, body: unknown = {}): Observable<T> {
    return this.http.put<T>(url, body);
  }

  descargarCsv(tipo: string): void {
    this.descargarReporte(tipo, 'csv');
  }

  descargarReporte(tipo: string, formato: 'csv' | 'excel' | 'pdf'): void {
    this.http.get('/api/reportes/export', { params: { tipo, formato }, responseType: 'blob' }).subscribe({
      next: (blob) => {
        const extension = formato === 'excel' ? 'xlsx' : formato;
        this.guardarBlob(blob, `${tipo}.${extension}`);
      },
    });
  }

  descargarPdfComprobante(comprobanteId: number, numero: string): void {
    this.http.get(`/api/comprobantes/${comprobanteId}/pdf`, { responseType: 'blob' }).subscribe({
      next: (blob) => this.guardarBlob(blob, `comprobante-${numero}.pdf`),
    });
  }

  private guardarBlob(blob: Blob, nombre: string): void {
    const url = URL.createObjectURL(blob);
    const enlace = document.createElement('a');
    enlace.href = url;
    enlace.download = nombre;
    enlace.click();
    URL.revokeObjectURL(url);
  }

  descargarXml(comprobanteId: number): void {
    this.http.get(`/api/sunat/comprobantes/${comprobanteId}/xml`, { responseType: 'text' }).subscribe({
      next: (xml) => {
        const blob = new Blob([xml], { type: 'application/xml;charset=utf-8' });
        const url = URL.createObjectURL(blob);
        const enlace = document.createElement('a');
        enlace.href = url;
        enlace.download = `comprobante-${comprobanteId}.xml`;
        enlace.click();
        URL.revokeObjectURL(url);
      },
    });
  }

  mensajeError(error: any, porDefecto = 'No se pudo completar la operación.'): string {
    return error?.error?.mensaje || error?.error?.error || porDefecto;
  }
}

export function comoFila(valor: unknown): Fila {
  return valor as Fila;
}
