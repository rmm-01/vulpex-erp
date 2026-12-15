import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-manufactura',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Manufactura y calidad</h1>
        <p>Órdenes de producción, merma, eficiencia e inspecciones de calidad</p>
      </div>
      <div class="acciones">
        @if (tab() === 'ordenes' && puedeOperar()) { <button class="btn btn-primario" type="button" (click)="abrirOrden()">+ Nueva orden</button> }
        @if (tab() === 'inspecciones' && puedeOperar()) { <button class="btn btn-primario" type="button" (click)="abrirInspeccion()">+ Nueva inspección</button> }
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'ordenes'" type="button" (click)="tab.set('ordenes')">Órdenes de producción</button>
      <button class="tab" [class.activo]="tab() === 'inspecciones'" type="button" (click)="tab.set('inspecciones')">Control de calidad</button>
    </div>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    <div class="kpi-grid">
      <div class="kpi destacado"><span>Órdenes</span><strong>{{ ordenes().length }}</strong><small>Órdenes registradas</small></div>
      <div class="kpi"><span>En proceso</span><strong>{{ conteo('en_proceso') }}</strong><small>En línea de producción</small></div>
      <div class="kpi"><span>Unidades producidas</span><strong>{{ num(unidades()) }}</strong><small>Acumulado de órdenes terminadas</small></div>
      <div class="kpi"><span>Inspecciones</span><strong>{{ inspecciones().length }}</strong><small>{{ aprobadas() }} aprobadas</small></div>
    </div>

    @if (tab() === 'ordenes') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Órdenes de producción</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Número</th><th>Producto</th><th class="num">Planificado</th><th class="num">Producido</th><th class="num">Merma</th><th class="num">Eficiencia</th><th>Estado</th><th>Inicio / Fin</th><th>Responsable</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (o of ordenes(); track o['id']) {
                <tr>
                  <td class="mono principal">{{ o['numero'] }}</td>
                  <td>{{ o['producto'] }}<br><span class="secundario mono">{{ o['productoCodigo'] }}</span></td>
                  <td class="num">{{ num(o['cantidadPlanificada'], 1) }}</td>
                  <td class="num">{{ num(o['cantidadProducida'], 1) }}</td>
                  <td class="num">{{ num(o['merma'], 1) }}</td>
                  <td class="num">{{ num(o['eficiencia'], 1) }}%</td>
                  <td><span class="badge {{ badge(o['estado']) }}">{{ estado(o['estado']) }}</span></td>
                  <td>{{ fecha(o['fechaInicio']) }}<br><span class="secundario">{{ o['fechaFin'] ? fecha(o['fechaFin']) : 'En curso' }}</span></td>
                  <td>{{ o['responsable'] || '—' }}</td>
                  <td>
                    <div class="acciones-celda">
                      @if (o['estado'] === 'planificada' && puedeOperar()) { <button class="btn btn-sm btn-exito" type="button" (click)="iniciar(o['id'])">Iniciar</button> }
                      @if (o['estado'] === 'en_proceso' && puedeOperar()) { <button class="btn btn-sm btn-primario" type="button" (click)="abrirCierre(o)">Terminar</button> }
                    </div>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="10" class="vacio">Sin órdenes de producción.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Inspecciones de calidad</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>ID</th><th>Orden</th><th>Producto</th><th>Fecha</th><th>Muestra</th><th>Resultado</th><th>Defectos</th><th>Observación</th><th>Responsable</th></tr></thead>
            <tbody>
              @for (i of inspecciones(); track i['id']) {
                <tr>
                  <td class="mono">#{{ i['id'] }}</td>
                  <td class="mono">{{ i['ordenNumero'] || '—' }}</td>
                  <td>{{ i['producto'] }}</td>
                  <td>{{ fecha(i['fecha']) }}</td>
                  <td class="mono">{{ i['muestra'] || '—' }}</td>
                  <td><span class="badge {{ badge(i['resultado']) }}">{{ estado(i['resultado']) }}</span></td>
                  <td>{{ i['defectos'] || '—' }}</td>
                  <td>{{ i['observacion'] || '—' }}</td>
                  <td>{{ i['responsable'] || '—' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="vacio">Sin inspecciones registradas.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalOrden()) {
      <div class="modal-fondo" (click)="modalOrden.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nueva orden de producción</h2><p>Planifica un lote de manufactura</p></div>
          <button class="btn-cerrar" type="button" (click)="modalOrden.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo ancho-total"><span>Producto</span>
              <select [(ngModel)]="ordenForm.productoId">
                @for (p of productos(); track p['id']) { <option [ngValue]="p['id']">{{ p['codigo'] }} · {{ p['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo"><span>Cantidad planificada</span><input type="number" min="1" step="0.01" [(ngModel)]="ordenForm.cantidadPlanificada" /></label>
            <label class="campo"><span>Responsable</span><input type="text" [(ngModel)]="ordenForm.responsable" /></label>
            <label class="campo ancho-total"><span>Observación</span><textarea [(ngModel)]="ordenForm.observacion"></textarea></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalOrden.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarOrden()">Crear orden</button>
        </div>
      </div>
    }

    @if (cierre(); as o) {
      <div class="modal-fondo" (click)="cierre.set(null)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Terminar {{ o['numero'] }}</h2><p>{{ o['producto'] }} · planificado {{ num(o['cantidadPlanificada'], 1) }} unidades</p></div>
          <button class="btn-cerrar" type="button" (click)="cierre.set(null)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Cantidad producida</span><input type="number" min="0" step="0.01" [(ngModel)]="cierreForm.cantidadProducida" /></label>
            <label class="campo"><span>Merma</span><input type="number" min="0" step="0.01" [(ngModel)]="cierreForm.merma" /></label>
            <label class="campo ancho-total"><span>Observación de cierre</span><textarea [(ngModel)]="cierreForm.observacion"></textarea></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="cierre.set(null)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="terminar(o['id'])">Terminar orden</button>
        </div>
      </div>
    }

    @if (modalInspeccion()) {
      <div class="modal-fondo" (click)="modalInspeccion.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nueva inspección de calidad</h2><p>Registra el resultado del muestreo</p></div>
          <button class="btn-cerrar" type="button" (click)="modalInspeccion.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Orden</span>
              <select [(ngModel)]="inspeccionForm.ordenId">
                <option [ngValue]="null">Sin orden</option>
                @for (o of ordenes(); track o['id']) { <option [ngValue]="o['id']">{{ o['numero'] }} · {{ o['producto'] }}</option> }
              </select>
            </label>
            <label class="campo"><span>Producto</span>
              <select [(ngModel)]="inspeccionForm.productoId">
                @for (p of productos(); track p['id']) { <option [ngValue]="p['id']">{{ p['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo"><span>Muestra</span><input type="text" [(ngModel)]="inspeccionForm.muestra" /></label>
            <label class="campo"><span>Resultado</span><select [(ngModel)]="inspeccionForm.resultado"><option value="aprobado">Aprobado</option><option value="observado">Observado</option><option value="rechazado">Rechazado</option></select></label>
            <label class="campo"><span>Defectos</span><input type="text" [(ngModel)]="inspeccionForm.defectos" /></label>
            <label class="campo"><span>Responsable</span><input type="text" [(ngModel)]="inspeccionForm.responsable" /></label>
            <label class="campo ancho-total"><span>Observación</span><textarea [(ngModel)]="inspeccionForm.observacion"></textarea></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalInspeccion.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarInspeccion()">Registrar</button>
        </div>
      </div>
    }
  `,
})
export class ManufacturaPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'ordenes' | 'inspecciones'>('ordenes');
  readonly ordenes = signal<Fila[]>([]);
  readonly inspecciones = signal<Fila[]>([]);
  readonly productos = signal<Fila[]>([]);
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalOrden = signal(false);
  readonly cierre = signal<Fila | null>(null);
  readonly modalInspeccion = signal(false);
  readonly puedeOperar = computed(() => this.erp.puede('OPERACIONES'));
  readonly unidades = computed(() => this.ordenes().reduce((s, o) => s + Number(o['cantidadProducida'] || 0), 0));
  readonly aprobadas = computed(() => this.inspecciones().filter((i) => i['resultado'] === 'aprobado').length);

  ordenForm = { productoId: 0, cantidadPlanificada: 10, responsable: '', observacion: '' };
  cierreForm = { cantidadProducida: 0, merma: 0, observacion: '' };
  inspeccionForm: { ordenId: number | null; productoId: number; muestra: string; resultado: string; defectos: string; responsable: string; observacion: string } = { ordenId: null, productoId: 0, muestra: '', resultado: 'aprobado', defectos: '', responsable: '', observacion: '' };

  ngOnInit(): void { this.cargar(); }

  conteo(estado: string): number { return this.ordenes().filter((o) => o['estado'] === estado).length; }

  cargar(): void {
    this.erp.get<Fila[]>('/api/manufactura/ordenes').subscribe({ next: (r) => this.ordenes.set(r), error: (e) => this.mostrar(this.erp.mensajeError(e), true) });
    this.erp.get<Fila[]>('/api/calidad/inspecciones').subscribe({ next: (r) => this.inspecciones.set(r), error: (e) => this.mostrar(this.erp.mensajeError(e), true) });
    this.erp.get<Fila[]>('/api/productos').subscribe({ next: (r) => this.productos.set(r), error: () => {} });
  }

  mostrar(mensaje: string, error = false): void { this.aviso.set(mensaje); this.esError.set(error); }

  abrirOrden(): void {
    this.ordenForm = { productoId: Number(this.productos()[0]?.['id'] ?? 0), cantidadPlanificada: 10, responsable: '', observacion: '' };
    this.modalOrden.set(true);
  }

  guardarOrden(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/manufactura/ordenes', this.ordenForm).subscribe({
      next: (o) => { this.guardando.set(false); this.modalOrden.set(false); this.mostrar(`Orden ${o['numero']} creada.`); this.cargar(); },
      error: (e) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(e), true); },
    });
  }

  iniciar(id: number): void {
    this.erp.post(`/api/manufactura/ordenes/${id}/iniciar`).subscribe({
      next: () => { this.mostrar('Orden iniciada.'); this.cargar(); },
      error: (e) => this.mostrar(this.erp.mensajeError(e), true),
    });
  }

  abrirCierre(o: Fila): void {
    this.cierreForm = { cantidadProducida: Number(o['cantidadPlanificada']), merma: 0, observacion: '' };
    this.cierre.set(o);
  }

  terminar(id: number): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post(`/api/manufactura/ordenes/${id}/terminar`, { cantidadProducida: Number(this.cierreForm.cantidadProducida), merma: Number(this.cierreForm.merma), observacion: this.cierreForm.observacion }).subscribe({
      next: () => { this.guardando.set(false); this.cierre.set(null); this.mostrar('Orden terminada.'); this.cargar(); },
      error: (e) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(e), true); },
    });
  }

  abrirInspeccion(): void {
    this.inspeccionForm = { ordenId: this.ordenes()[0] ? Number(this.ordenes()[0]['id']) : null, productoId: Number(this.productos()[0]?.['id'] ?? 0), muestra: '', resultado: 'aprobado', defectos: '', responsable: '', observacion: '' };
    this.modalInspeccion.set(true);
  }

  guardarInspeccion(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post('/api/calidad/inspecciones', this.inspeccionForm).subscribe({
      next: () => { this.guardando.set(false); this.modalInspeccion.set(false); this.mostrar('Inspección registrada.'); this.cargar(); },
      error: (e) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(e), true); },
    });
  }
}
