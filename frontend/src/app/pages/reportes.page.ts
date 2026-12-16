import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila, ReportesData } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-reportes',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Reportes gerenciales</h1>
        <p>Valorización de inventario a costo promedio, ventas, asistencia y producción</p>
      </div>
      <div class="acciones">
        <select [ngModel]="tipoExportacion()" (ngModelChange)="tipoExportacion.set($event)" aria-label="Tipo de reporte a exportar">
          <option value="inventario">Inventario</option>
          <option value="ventas">Ventas</option>
          <option value="comprobantes">Comprobantes</option>
        </select>
        <button class="btn" type="button" (click)="erp.descargarReporte(tipoExportacion(), 'csv')">CSV</button>
        <button class="btn" type="button" (click)="erp.descargarReporte(tipoExportacion(), 'excel')">Excel</button>
        <button class="btn" type="button" (click)="erp.descargarReporte(tipoExportacion(), 'pdf')">PDF</button>
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    @if (error(); as mensaje) { <div class="aviso aviso-error">{{ mensaje }}</div> }
    @if (aviso(); as mensaje) { <div class="aviso aviso-ok">{{ mensaje }}</div> }

    @if (!datos()) {
      <p class="cargando">Cargando reportes…</p>
    } @else {
      <div class="kpi-grid">
        <div class="kpi destacado"><span>Valor inventario (costo)</span><strong>{{ money(totalCosto()) }}</strong><small>Existencias valorizadas al costo promedio</small></div>
        <div class="kpi"><span>Valor inventario (venta)</span><strong>{{ money(totalVenta()) }}</strong><small>Potencial de venta</small></div>
        <div class="kpi"><span>Ventas acumuladas</span><strong>{{ money(totalVentas()) }}</strong><small>Pedidos no anulados</small></div>
        <div class="kpi"><span>Unidades producidas</span><strong>{{ num(totalProduccion()) }} und</strong><small>Órdenes de manufactura del mes</small></div>
      </div>

      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Valorización de inventario</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Código</th><th>Producto</th><th>Categoría</th><th class="num">Stock</th><th class="num">Costo prom.</th><th class="num">Precio</th><th class="num">Valor costo</th><th class="num">Valor venta</th></tr></thead>
            <tbody>
              @for (f of datos()!.valorizacion; track f['codigo']) {
                <tr>
                  <td class="mono">{{ f['codigo'] }}</td>
                  <td class="principal">{{ f['producto'] }}</td>
                  <td>{{ f['categoria'] }}</td>
                  <td class="num">{{ num(f['stockTotal'], 1) }}</td>
                  <td class="num">{{ money(f['costo']) }}</td>
                  <td class="num">{{ money(f['precio']) }}</td>
                  <td class="num">{{ money(f['valorCosto']) }}</td>
                  <td class="num principal">{{ money(f['valorVenta']) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>

      <div class="grid-2">
        <section class="tabla-card">
          <div class="tabla-card-cabecera"><h2>Ventas por cliente</h2></div>
          <div class="tabla-envoltorio">
            <table class="tabla">
              <thead><tr><th>Cliente</th><th class="num">Pedidos</th><th class="num">Total</th></tr></thead>
              <tbody>
                @for (f of datos()!.ventasPorCliente; track f['cliente']) {
                  <tr><td class="principal">{{ f['cliente'] }}</td><td class="num">{{ f['pedidos'] }}</td><td class="num">{{ money(f['total']) }}</td></tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        <section class="tabla-card">
          <div class="tabla-card-cabecera"><h2>Manufactura por producto (mes actual)</h2></div>
          <div class="tabla-envoltorio">
            <table class="tabla">
              <thead><tr><th>Producto</th><th class="num">Órdenes</th><th class="num">Unidades</th><th class="num">Merma</th></tr></thead>
              <tbody>
                @for (f of datos()!.produccion; track f['producto']) {
                  <tr><td class="principal">{{ f['producto'] }}</td><td class="num">{{ f['ordenes'] }}</td><td class="num">{{ num(f['unidades'], 1) }}</td><td class="num">{{ num(f['merma'], 1) }}</td></tr>
                } @empty {
                  <tr><td colspan="4" class="vacio">Sin producción en el mes.</td></tr>
                }
              </tbody>
            </table>
          </div>
        </section>
      </div>

      <section class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Asistencia del mes por empleado</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Empleado</th><th>Área</th><th class="num">Días registrados</th><th class="num">Presentes</th><th class="num">Faltas</th><th class="num">Horas</th></tr></thead>
            <tbody>
              @for (f of datos()!.asistencia; track f['empleado']) {
                <tr>
                  <td class="principal">{{ f['empleado'] }}</td>
                  <td>{{ f['area'] }}</td>
                  <td class="num">{{ f['diasRegistrados'] }}</td>
                  <td class="num">{{ f['presentes'] ?? 0 }}</td>
                  <td class="num">{{ f['faltas'] ?? 0 }}</td>
                  <td class="num">{{ num(f['horas'], 1) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </section>

      <section class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Cierres mensuales</h2>
          <div class="filtros">
            <input type="month" [ngModel]="periodo()" (ngModelChange)="periodo.set($event)" />
            @if (puedeCerrar()) {
              <button class="btn btn-sm btn-primario" type="button" [disabled]="guardando()" (click)="cerrarMes()">Cerrar periodo</button>
            }
            <button class="btn btn-sm" type="button" (click)="cargarCierres()">Actualizar</button>
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Periodo</th><th>Cerrado en</th><th>Usuario</th><th class="num">Ventas</th><th class="num">Compras</th><th class="num">Inventario costo</th><th class="num">Producción</th></tr></thead>
            <tbody>
              @for (c of cierres(); track c['periodo']) {
                <tr>
                  <td class="mono principal">{{ c['periodo'] }}</td>
                  <td>{{ fechaHora(c['cerradoEn']) }}</td>
                  <td>{{ c['usuario'] || '-' }}</td>
                  <td class="num">{{ money(c['resumen']?.ventas?.total) }}</td>
                  <td class="num">{{ money(c['resumen']?.compras?.total) }}</td>
                  <td class="num">{{ money(c['resumen']?.inventario?.valorCosto) }}</td>
                  <td class="num">{{ num(c['resumen']?.produccion?.unidades, 1) }}</td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="vacio">Sin cierres mensuales registrados.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </section>
    }
  `,
})
export class ReportesPage extends PaginaBase implements OnInit {
  readonly erp = inject(ErpService);
  readonly datos = signal<ReportesData | null>(null);
  readonly error = signal<string | null>(null);
  readonly aviso = signal<string | null>(null);
  readonly cierres = signal<Fila[]>([]);
  readonly periodo = signal(new Date().toISOString().slice(0, 7));
  readonly tipoExportacion = signal<'inventario' | 'ventas' | 'comprobantes'>('inventario');
  readonly guardando = signal(false);
  readonly puedeCerrar = computed(() => this.erp.puede('GERENCIA'));

  readonly totalCosto = computed(() => (this.datos()?.valorizacion ?? []).reduce((s, f) => s + Number(f['valorCosto'] || 0), 0));
  readonly totalVenta = computed(() => (this.datos()?.valorizacion ?? []).reduce((s, f) => s + Number(f['valorVenta'] || 0), 0));
  readonly totalVentas = computed(() => (this.datos()?.ventasPorCliente ?? []).reduce((s: number, f) => s + Number(f['total'] || 0), 0));
  readonly totalProduccion = computed(() => (this.datos()?.produccion ?? []).reduce((s, f) => s + Number(f['unidades'] || 0), 0));

  ngOnInit(): void {
    this.cargar();
    this.cargarCierres();
  }

  cargar(): void {
    this.error.set(null);
    this.erp.get<ReportesData>('/api/reportes').subscribe({
      next: (datos) => this.datos.set(datos),
      error: (error) => this.error.set(this.erp.mensajeError(error)),
    });
  }

  cargarCierres(): void {
    this.erp.get<Fila[]>('/api/cierres').subscribe({
      next: (filas) => this.cierres.set(filas),
      error: (error) => this.error.set(this.erp.mensajeError(error)),
    });
  }

  cerrarMes(): void {
    if (this.guardando()) return;
    this.aviso.set(null);
    this.guardando.set(true);
    this.erp.post<Fila>(`/api/cierres/${this.periodo()}`).subscribe({
      next: (c) => {
        this.guardando.set(false);
        this.aviso.set(`Cierre ${c['periodo']} registrado.`);
        this.cargarCierres();
      },
      error: (error) => { this.guardando.set(false); this.error.set(this.erp.mensajeError(error)); },
    });
  }
}
