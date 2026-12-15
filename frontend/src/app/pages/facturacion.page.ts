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
        <h1>Facturación</h1>
        <p>Comprobantes internos de demostración, series y correlativos</p>
      </div>
      <div class="acciones">
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    <div class="grid-2">
      @for (s of series(); track s['tipo']) {
        <div class="kpi">
          <span>Serie {{ s['tipo'] }}</span>
          <strong>{{ s['serie'] }}-{{ s['correlativo'] }}</strong>
          <small>Último correlativo emitido</small>
        </div>
      }
    </div>

    <div class="tabla-card">
      <div class="tabla-card-cabecera">
        <h2>Comprobantes emitidos</h2>
        <div class="filtros">
          <select [ngModel]="filtroTipo()" (ngModelChange)="filtroTipo.set($event); cargarComprobantes()">
            <option value="">Todos los tipos</option>
            <option value="factura">Factura</option>
            <option value="boleta">Boleta</option>
          </select>
          <select [ngModel]="filtroEstado()" (ngModelChange)="filtroEstado.set($event); cargarComprobantes()">
            <option value="">Todos los estados</option>
            <option value="emitido">Emitido</option>
            <option value="anulado">Anulado</option>
          </select>
        </div>
      </div>
      <div class="tabla-envoltorio">
        <table class="tabla">
          <thead><tr><th>Número</th><th>Tipo</th><th>Fecha</th><th>Cliente</th><th>Pedido</th><th class="num">Subtotal</th><th class="num">IGV</th><th class="num">Total</th><th>Estado</th><th>Acciones</th></tr></thead>
          <tbody>
            @for (c of comprobantes(); track c['id']) {
              <tr>
                <td class="mono principal">{{ c['numeroCompleto'] }}</td>
                <td>{{ estado(c['tipo']) }}</td>
                <td>{{ fecha(c['fecha']) }}</td>
                <td>{{ c['cliente'] }}<br><span class="secundario mono">{{ c['clienteDocumento'] }}</span></td>
                <td class="mono">{{ c['pedidoNumero'] || '—' }}</td>
                <td class="num">{{ money(c['subtotal']) }}</td>
                <td class="num">{{ money(c['igv']) }}</td>
                <td class="num principal">{{ money(c['total']) }}</td>
                <td><span class="badge {{ badge(c['estado']) }}">{{ estado(c['estado']) }}</span></td>
                <td>
                  @if (c['estado'] === 'emitido' && puedeFacturar()) {
                    <button class="btn btn-sm btn-peligro" type="button" (click)="anular(c['id'])">Anular</button>
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="10" class="vacio">No hay comprobantes para el filtro.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>
  `,
})
export class FacturacionPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly comprobantes = signal<Fila[]>([]);
  readonly series = signal<Fila[]>([]);
  readonly filtroTipo = signal('');
  readonly filtroEstado = signal('');
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly puedeFacturar = computed(() => this.erp.puede('VENTAS'));

  ngOnInit(): void {
    this.cargar();
  }

  cargar(): void {
    this.cargarComprobantes();
    this.erp.get<Fila[]>('/api/series').subscribe({
      next: (filas) => this.series.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarComprobantes(): void {
    this.erp.get<Fila[]>('/api/comprobantes', { tipo: this.filtroTipo() || null, estado: this.filtroEstado() || null }).subscribe({
      next: (filas) => this.comprobantes.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  anular(id: number): void {
    this.erp.post<Fila>(`/api/comprobantes/${id}/anular`).subscribe({
      next: (c) => {
        this.mostrar(`Comprobante ${c['numeroCompleto']} anulado.`);
        this.cargar();
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }
}
