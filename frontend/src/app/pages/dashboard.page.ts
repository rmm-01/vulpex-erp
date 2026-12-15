import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ErpService } from '../core/erp.service';
import { DashboardData, Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-dashboard',
  imports: [],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Dashboard ejecutivo</h1>
        <p>Resumen operativo del negocio · {{ usuario()?.nombre }} ({{ usuario()?.rol }})</p>
      </div>
      <div class="acciones">
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    @if (error(); as mensaje) { <div class="aviso aviso-error">{{ mensaje }}</div> }
    @if (!datos()) {
      <p class="cargando">Cargando indicadores…</p>
    } @else {
      <div class="kpi-grid">
        <div class="kpi destacado">
          <span>Ventas del mes</span>
          <strong>{{ money(kpis()['ventasMes']) }}</strong>
          <small>Pedidos confirmados y despachados</small>
        </div>
        <div class="kpi">
          <span>Facturado del mes</span>
          <strong>{{ money(kpis()['facturadoMes']) }}</strong>
          <small>Comprobantes emitidos</small>
        </div>
        <div class="kpi">
          <span>Producción del mes</span>
          <strong>{{ num(kpis()['unidadesProducidas']) }} und</strong>
          <small>Unidades terminadas en manufactura</small>
        </div>
        <div class="kpi">
          <span>Pedidos en curso</span>
          <strong>{{ num(kpis()['pedidosPendientes']) }}</strong>
          <small>Borradores y confirmados</small>
        </div>
        <div class="kpi alerta">
          <span>Stock bajo mínimo</span>
          <strong>{{ num(kpis()['productosStockBajo']) }}</strong>
          <small>Líneas de almacén en alerta</small>
        </div>
        <div class="kpi">
          <span>Compras pendientes</span>
          <strong>{{ num(kpis()['comprasPendientes']) }}</strong>
          <small>Órdenes por recibir</small>
        </div>
        <div class="kpi">
          <span>Equipos en taller</span>
          <strong>{{ num(kpis()['equiposTaller']) }}</strong>
          <small>Flota en mantenimiento</small>
        </div>
        <div class="kpi">
          <span>Asistencia hoy</span>
          <strong>{{ num(kpis()['asistenciaHoy'], 1) }}%</strong>
          <small>Personal presente</small>
        </div>
      </div>

      <div class="grid-2">
        <section class="tarjeta">
          <h2>Ventas por mes</h2>
          <div class="chart-barras">
            @for (barra of datos()!.ventasPorMes; track barra.mes) {
              <div class="chart-col">
                <span class="chart-valor">{{ money(barra.total, 0) }}</span>
                <div class="chart-barra" [style.height.%]="alturaBarra(barra.total)"></div>
                <span class="chart-mes">{{ mes(barra.mes) }}</span>
              </div>
            }
          </div>
        </section>

        <section class="tarjeta">
          <h2>Alertas operativas</h2>
          @if (datos()!.alertas.length === 0) {
            <p class="secundario">Sin alertas pendientes.</p>
          } @else {
            <div class="lista-alertas">
              @for (alerta of datos()!.alertas; track $index) {
                <div class="alerta-item">
                  <strong>{{ alerta['titulo'] }}</strong>
                  <span>{{ alerta['detalle'] }}</span>
                </div>
              }
            </div>
          }
        </section>
      </div>

      <div class="grid-2">
        <section class="tabla-card">
          <div class="tabla-card-cabecera"><h2>Stock crítico</h2></div>
          <div class="tabla-envoltorio">
            <table class="tabla">
              <thead><tr><th>Producto</th><th>Almacén</th><th class="num">Stock</th><th class="num">Mínimo</th><th class="num">Déficit</th></tr></thead>
              <tbody>
                @for (s of datos()!.stockCritico; track s['codigo'] + s['almacen']) {
                  <tr>
                    <td><span class="principal">{{ s['producto'] }}</span><br><span class="secundario mono">{{ s['codigo'] }}</span></td>
                    <td>{{ s['almacen'] }}</td>
                    <td class="num">{{ num(s['cantidad'], 1) }}</td>
                    <td class="num">{{ num(s['stockMinimo'], 1) }}</td>
                    <td class="num"><span class="badge rojo">{{ num(s['deficit'], 1) }}</span></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        <section class="tabla-card">
          <div class="tabla-card-cabecera"><h2>Últimos movimientos de stock</h2></div>
          <div class="tabla-envoltorio">
            <table class="tabla">
              <thead><tr><th>Producto</th><th>Almacén</th><th>Tipo</th><th class="num">Cantidad</th></tr></thead>
              <tbody>
                @for (m of datos()!.ultimosMovimientos; track m['id']) {
                  <tr>
                    <td>{{ m['producto'] }}<br><span class="secundario">{{ fecha(m['fecha']) }}</span></td>
                    <td>{{ m['almacen'] }}</td>
                    <td><span class="badge {{ badge(m['tipo']) }}">{{ estado(m['tipo']) }}</span></td>
                    <td class="num">{{ num(m['cantidad'], 1) }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>
      </div>
    }
  `,
})
export class DashboardPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly usuario = this.erp.usuario;
  readonly datos = signal<DashboardData | null>(null);
  readonly error = signal<string | null>(null);
  readonly kpis = computed<Record<string, number>>(() => this.datos()?.kpis ?? {});
  private readonly maxVenta = computed(() => Math.max(1, ...(this.datos()?.ventasPorMes ?? []).map((v) => Number(v.total) || 0)));

  ngOnInit(): void {
    this.cargar();
  }

  cargar(): void {
    this.error.set(null);
    this.erp.get<DashboardData>('/api/dashboard').subscribe({
      next: (datos) => this.datos.set(datos),
      error: (error) => this.error.set(this.erp.mensajeError(error)),
    });
  }

  alturaBarra(total: number): number {
    return Math.max(6, Math.round((Number(total) / this.maxVenta()) * 100));
  }
}
