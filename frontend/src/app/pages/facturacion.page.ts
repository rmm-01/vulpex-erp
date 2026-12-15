import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-facturacion',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Facturación y SUNAT simulada</h1>
        <p>Comprobantes internos, XML UBL 2.1, firma XMLDSig-like RSA-SHA256 y CDR simulado · {{ sunatInfo()?.['ambiente'] }}</p>
      </div>
      <div class="acciones"><button class="btn" type="button" (click)="cargar()">Actualizar</button></div>
    </header>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    <div class="kpi-grid">
      @for (s of series(); track s['tipo']) {
        <div class="kpi"><span>Serie {{ s['tipo'] }}</span><strong>{{ s['serie'] }}-{{ s['correlativo'] }}</strong><small>Último correlativo emitido</small></div>
      }
      <div class="kpi destacado"><span>Ambiente SUNAT</span><strong>{{ sunatInfo()?.['ambiente'] || 'beta-simulado' }}</strong><small>RUC {{ sunatInfo()?.['rucEmisor'] || '20123456789' }}</small></div>
      <div class="kpi"><span>Firma</span><strong>RSA-SHA256</strong><small>Simulada · sin certificado real</small></div>
    </div>

    <div class="tabla-card">
      <div class="tabla-card-cabecera">
        <h2>Comprobantes y estado SUNAT</h2>
        <div class="filtros">
          <select [ngModel]="filtroTipo()" (ngModelChange)="filtroTipo.set($event)">
            <option value="">Todos los tipos</option>
            <option value="factura">Factura</option>
            <option value="boleta">Boleta</option>
          </select>
          <select [ngModel]="filtroSunat()" (ngModelChange)="filtroSunat.set($event)">
            <option value="">Todos los estados SUNAT</option>
            <option value="pendiente">Pendiente</option>
            <option value="aceptado">Aceptado</option>
            <option value="rechazado">Rechazado</option>
            <option value="baja_aceptada">Baja aceptada</option>
          </select>
        </div>
      </div>
      <div class="tabla-envoltorio">
        <table class="tabla">
          <thead><tr><th>Número</th><th>Tipo</th><th>Fecha</th><th>Cliente</th><th class="num">Total</th><th>Comprobante</th><th>SUNAT simulado</th><th>Código / Mensaje</th><th>Acciones</th></tr></thead>
          <tbody>
            @for (c of visibles(); track c['comprobanteId']) {
              <tr>
                <td class="mono principal">{{ c['numeroCompleto'] }}</td>
                <td>{{ estado(c['tipo']) }}</td>
                <td>{{ fecha(c['fecha']) }}</td>
                <td>{{ c['cliente'] }}<br><span class="secundario mono">{{ c['clienteDocumento'] }}</span></td>
                <td class="num principal">{{ money(c['total']) }}</td>
                <td><span class="badge {{ badge(c['estado']) }}">{{ estado(c['estado']) }}</span></td>
                <td><span class="badge {{ badge(c['estadoSunat'] === 'aceptado' ? 'aprobado' : c['estadoSunat'] === 'rechazado' ? 'rechazado' : c['estadoSunat'] === 'baja_aceptada' ? 'anulado' : 'pendiente') }}">{{ estado(c['estadoSunat']) }}</span></td>
                <td>{{ c['codigoRespuesta'] || '—' }}<br><span class="secundario">{{ c['descripcionRespuesta'] || 'Sin envío' }}</span></td>
                <td>
                  <div class="acciones-celda">
                    @if (puedeFacturar() && c['estado'] === 'emitido' && (c['estadoSunat'] === 'pendiente' || c['estadoSunat'] === 'rechazado')) {
                      <button class="btn btn-sm btn-exito" type="button" (click)="emitirSunat(c['comprobanteId'])">Enviar SUNAT</button>
                    }
                    <button class="btn btn-sm" type="button" (click)="erp.descargarPdfComprobante(c['comprobanteId'], c['numeroCompleto'])">PDF</button>
                    @if (c['estadoSunat'] !== 'pendiente') {
                      <button class="btn btn-sm" type="button" (click)="erp.descargarXml(c['comprobanteId'])">XML</button>
                    }
                    @if (puedeFacturar() && c['estadoSunat'] === 'aceptado') {
                      <button class="btn btn-sm btn-peligro" type="button" (click)="bajaSunat(c['comprobanteId'])">Baja</button>
                    }
                    @if (c['estado'] === 'emitido' && puedeFacturar()) {
                      <button class="btn btn-sm btn-peligro" type="button" (click)="anular(c['comprobanteId'])">Anular</button>
                    }
                  </div>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="9" class="vacio">No hay comprobantes para el filtro.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>
    <p class="nota-pie">Módulo de demostración: el XML y la firma son simulados con fines de portafolio; no se envían documentos a SUNAT ni tienen validez tributaria.</p>
  `,
})
export class FacturacionPage extends PaginaBase implements OnInit {
  readonly erp = inject(ErpService);
  readonly comprobantes = signal<Fila[]>([]);
  readonly series = signal<Fila[]>([]);
  readonly sunatInfo = signal<Fila | null>(null);
  readonly filtroTipo = signal('');
  readonly filtroSunat = signal('');
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly puedeFacturar = computed(() => this.erp.puede('VENTAS'));
  readonly visibles = computed(() => this.comprobantes().filter((c) =>
    (!this.filtroTipo() || c['tipo'] === this.filtroTipo()) && (!this.filtroSunat() || c['estadoSunat'] === this.filtroSunat())));

  ngOnInit(): void { this.cargar(); }

  cargar(): void {
    this.erp.get<Fila[]>('/api/sunat/comprobantes').subscribe({ next: (r) => this.comprobantes.set(r), error: (e) => this.mostrar(this.erp.mensajeError(e), true) });
    this.erp.get<Fila[]>('/api/series').subscribe({ next: (r) => this.series.set(r), error: () => {} });
    this.erp.get<Fila>('/api/sunat/estado').subscribe({ next: (r) => this.sunatInfo.set(r), error: () => {} });
  }

  mostrar(mensaje: string, error = false): void { this.aviso.set(mensaje); this.esError.set(error); }

  emitirSunat(id: number): void {
    this.erp.post<Fila>(`/api/sunat/comprobantes/${id}/emitir`).subscribe({
      next: (d) => { this.mostrar(`SUNAT simulada: ${d['estadoSunat']} (código ${d['codigoRespuesta']}).`); this.cargar(); },
      error: (e) => this.mostrar(this.erp.mensajeError(e), true),
    });
  }

  bajaSunat(id: number): void {
    this.erp.post<Fila>(`/api/sunat/comprobantes/${id}/baja`).subscribe({
      next: () => { this.mostrar('Comunicación de baja aceptada (simulada).'); this.cargar(); },
      error: (e) => this.mostrar(this.erp.mensajeError(e), true),
    });
  }

  anular(id: number): void {
    this.erp.post<Fila>(`/api/comprobantes/${id}/anular`).subscribe({
      next: (c) => { this.mostrar(`Comprobante ${c['numeroCompleto']} anulado.`); this.cargar(); },
      error: (e) => this.mostrar(this.erp.mensajeError(e), true),
    });
  }
}
