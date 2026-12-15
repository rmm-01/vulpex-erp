import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

interface LineaCompraForm {
  productoId: number;
  cantidad: number;
  costoUnitario: number;
}

@Component({
  selector: 'app-logistica',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Logística y compras</h1>
        <p>Proveedores, órdenes de compra y recepción en almacén</p>
      </div>
      <div class="acciones">
        @if (tab() === 'ordenes' && puedeLogistica()) {
          <button class="btn btn-primario" type="button" (click)="abrirNuevaOrden()">+ Nueva orden</button>
        }
        @if (tab() === 'proveedores' && puedeLogistica()) {
          <button class="btn btn-primario" type="button" (click)="abrirProveedor()">+ Nuevo proveedor</button>
        }
        @if (tab() === 'requerimientos' && puedeLogistica()) {
          <button class="btn btn-primario" type="button" (click)="abrirRequerimiento()">+ Nuevo requerimiento</button>
        }
      </div>
    </header>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'ordenes'" type="button" (click)="tab.set('ordenes')">Órdenes de compra</button>
      <button class="tab" [class.activo]="tab() === 'requerimientos'" type="button" (click)="tab.set('requerimientos'); cargarRequerimientos()">Requerimientos</button>
      <button class="tab" [class.activo]="tab() === 'proveedores'" type="button" (click)="tab.set('proveedores')">Proveedores</button>
    </div>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    @if (tab() === 'ordenes') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Órdenes de compra</h2>
          <div class="filtros">
            <select [ngModel]="filtroEstado()" (ngModelChange)="filtroEstado.set($event); cargarOrdenes()">
              <option value="">Todos los estados</option>
              <option value="pendiente">Pendiente</option>
              <option value="recibida">Recibida</option>
              <option value="anulada">Anulada</option>
            </select>
            <button class="btn btn-sm" type="button" (click)="cargarOrdenes()">Actualizar</button>
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Número</th><th>Proveedor</th><th>Fecha</th><th>Estado</th><th class="num">Líneas</th><th class="num">Subtotal</th><th class="num">IGV</th><th class="num">Total</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (o of ordenes(); track o['id']) {
                <tr>
                  <td class="mono principal">{{ o['numero'] }}</td>
                  <td>{{ o['proveedor'] }}<br><span class="secundario">{{ o['creadoPor'] }}</span></td>
                  <td>{{ fecha(o['fecha']) }}</td>
                  <td><span class="badge {{ badge(o['estado']) }}">{{ estado(o['estado']) }}</span></td>
                  <td class="num">{{ o['cantidadLineas'] }}</td>
                  <td class="num">{{ money(o['subtotal']) }}</td>
                  <td class="num">{{ money(o['igv']) }}</td>
                  <td class="num principal">{{ money(o['total']) }}</td>
                  <td>
                    <div class="acciones-celda">
                      <button class="btn btn-sm" type="button" (click)="verOrden(o['id'])">Ver</button>
                      @if (o['estado'] === 'pendiente' && puedeRecepcion()) {
                        <button class="btn btn-sm btn-exito" type="button" (click)="recibir(o['id'])">Recibir</button>
                      }
                      @if (o['estado'] === 'pendiente' && puedeLogistica()) {
                        <button class="btn btn-sm btn-peligro" type="button" (click)="anular(o['id'])">Anular</button>
                      }
                    </div>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="vacio">No hay órdenes de compra para el filtro seleccionado.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else if (tab() === 'requerimientos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Requerimientos de compra</h2><button class="btn btn-sm" type="button" (click)="cargarRequerimientos()">Actualizar</button></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Número</th><th>Descripción</th><th>Área</th><th class="num">Monto est.</th><th>Estado</th><th>Solicitante</th><th>Aprobador</th><th>Fecha</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (r of requerimientos(); track r['id']) {
                <tr>
                  <td class="mono principal">{{ r['numero'] }}</td>
                  <td>{{ r['descripcion'] }}@if (r['motivoRechazo']) { <br><span class="secundario">{{ r['motivoRechazo'] }}</span> }</td>
                  <td>{{ r['area'] }}</td>
                  <td class="num">{{ money(r['montoEstimado']) }}</td>
                  <td><span class="badge {{ badge(r['estado']) }}">{{ estado(r['estado']) }}</span></td>
                  <td>{{ r['solicitante'] }}</td>
                  <td>{{ r['aprobador'] || '-' }}</td>
                  <td>{{ fecha(r['fecha']) }}</td>
                  <td>
                    <div class="acciones-celda">
                      @if (r['estado'] === 'pendiente' && puedeAprobar()) {
                        <button class="btn btn-sm btn-exito" type="button" (click)="decidirRequerimiento(r['id'], 'aprobar')">Aprobar</button>
                        <button class="btn btn-sm btn-peligro" type="button" (click)="decidirRequerimiento(r['id'], 'rechazar')">Rechazar</button>
                      }
                    </div>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="vacio">Sin requerimientos registrados.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Directorio de proveedores</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>RUC</th><th>Proveedor</th><th>Contacto</th><th>Teléfono</th><th>Email</th><th>Estado</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (p of proveedores(); track p['id']) {
                <tr>
                  <td class="mono">{{ p['ruc'] }}</td>
                  <td class="principal">{{ p['nombre'] }}</td>
                  <td>{{ p['contacto'] }}</td>
                  <td>{{ p['telefono'] }}</td>
                  <td>{{ p['email'] }}</td>
                  <td><span class="badge {{ badge(p['activo'] ? 'activo' : 'inactivo') }}">{{ p['activo'] ? 'Activo' : 'Inactivo' }}</span></td>
                  <td>
                    @if (puedeLogistica()) {
                      <button class="btn btn-sm" type="button" (click)="abrirProveedor(p)">Editar</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalOrden()) {
      <div class="modal-fondo" (click)="modalOrden.set(false)"></div>
      <div class="modal modal-ancho">
        <div class="modal-cabecera">
          <div><h2>Nueva orden de compra</h2><p>El stock ingresa cuando se marca como recibida.</p></div>
          <button class="btn-cerrar" type="button" (click)="modalOrden.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo">
              <span>Proveedor</span>
              <select [(ngModel)]="ordenForm.proveedorId">
                @for (p of proveedores(); track p['id']) { <option [ngValue]="p['id']">{{ p['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo ancho-total"><span>Observación</span><input type="text" [(ngModel)]="ordenForm.observacion" /></label>
          </div>
          <div>
            <p class="subtitulo">Líneas de compra</p>
            @for (linea of ordenForm.lineas; track $index) {
              <div class="fila-linea">
                <label class="campo">
                  <span>Producto</span>
                  <select [(ngModel)]="linea.productoId" (ngModelChange)="actualizarCosto(linea)">
                    @for (prod of productos(); track prod['id']) {
                      <option [ngValue]="prod['id']">{{ prod['codigo'] }} · {{ prod['nombre'] }}</option>
                    }
                  </select>
                </label>
                <label class="campo"><span>Cantidad</span><input type="number" min="0.01" step="0.01" [(ngModel)]="linea.cantidad" /></label>
                <label class="campo"><span>Costo unit. (USD)</span><input type="number" min="0" step="0.01" [(ngModel)]="linea.costoUnitario" /></label>
                <button class="btn btn-sm btn-peligro" type="button" (click)="ordenForm.lineas.splice($index, 1)" [disabled]="ordenForm.lineas.length === 1">Quitar</button>
              </div>
            }
            <button class="btn btn-sm" type="button" (click)="agregarLinea()">+ Agregar línea</button>
          </div>
          <div class="resumen-linea"><span>Subtotal</span><strong>{{ money(subtotalFormulario()) }}</strong></div>
          <div class="resumen-linea"><span>Total con IGV</span><strong class="principal">{{ money(subtotalFormulario() * 1.18) }}</strong></div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalOrden.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="crearOrden()">Guardar orden</button>
        </div>
      </div>
    }

    @if (proveedorModal()) {
      <div class="modal-fondo" (click)="cerrarProveedor()"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ proveedorEditId() ? 'Editar proveedor' : 'Nuevo proveedor' }}</h2><p>Datos del proveedor</p></div>
          <button class="btn-cerrar" type="button" (click)="cerrarProveedor()">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>RUC</span><input type="text" [(ngModel)]="proveedorForm.ruc" /></label>
            <label class="campo"><span>Razón social</span><input type="text" [(ngModel)]="proveedorForm.nombre" /></label>
            <label class="campo"><span>Contacto</span><input type="text" [(ngModel)]="proveedorForm.contacto" /></label>
            <label class="campo"><span>Teléfono</span><input type="text" [(ngModel)]="proveedorForm.telefono" /></label>
            <label class="campo ancho-total"><span>Email</span><input type="email" [(ngModel)]="proveedorForm.email" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="cerrarProveedor()">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarProveedor()">Guardar</button>
        </div>
      </div>
    }

    @if (requerimientoModal()) {
      <div class="modal-fondo" (click)="requerimientoModal.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nuevo requerimiento</h2><p>Queda pendiente de aprobación por Gerencia o Administración</p></div>
          <button class="btn-cerrar" type="button" (click)="requerimientoModal.set(false)">×</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo ancho-total"><span>Descripción</span><input type="text" [(ngModel)]="requerimientoForm.descripcion" /></label>
            <label class="campo"><span>Área</span><input type="text" [(ngModel)]="requerimientoForm.area" /></label>
            <label class="campo"><span>Monto estimado (USD)</span><input type="number" min="0" step="0.01" [(ngModel)]="requerimientoForm.montoEstimado" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="requerimientoModal.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="crearRequerimiento()">Enviar</button>
        </div>
      </div>
    }

    @if (detalle(); as o) {
      <div class="modal-fondo" (click)="detalle.set(null)"></div>
      <div class="modal modal-ancho">
        <div class="modal-cabecera">
          <div><h2>{{ o['numero'] }} · {{ o['proveedor'] }}</h2><p>{{ fecha(o['fecha']) }} · {{ o['observacion'] || 'Sin observación' }}</p></div>
          <button class="btn-cerrar" type="button" (click)="detalle.set(null)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="detalle-grid">
            <div class="detalle-item"><span>Estado</span><strong><span class="badge {{ badge(o['estado']) }}">{{ estado(o['estado']) }}</span></strong></div>
            <div class="detalle-item"><span>Subtotal</span><strong>{{ money(o['subtotal']) }}</strong></div>
            <div class="detalle-item"><span>IGV</span><strong>{{ money(o['igv']) }}</strong></div>
            <div class="detalle-item"><span>Total</span><strong>{{ money(o['total']) }}</strong></div>
          </div>
          <div class="tabla-card">
            <div class="tabla-envoltorio">
              <table class="tabla">
                <thead><tr><th>Producto</th><th class="num">Cantidad</th><th class="num">Costo unit.</th><th class="num">Subtotal</th></tr></thead>
                <tbody>
                  @for (l of o['lineas']; track l['id']) {
                    <tr><td>{{ l['producto'] }}<br><span class="secundario mono">{{ l['codigo'] }}</span></td><td class="num">{{ num(l['cantidad'], 1) }} {{ l['unidad'] }}</td><td class="num">{{ money(l['costoUnitario']) }}</td><td class="num">{{ money(l['subtotal']) }}</td></tr>
                  }
                </tbody>
              </table>
            </div>
          </div>
        </div>
        <div class="modal-pie">
          @if (o['estado'] === 'pendiente' && puedeRecepcion()) {
            <button class="btn btn-exito" type="button" (click)="recibir(o['id'])">Recibir en almacén</button>
          }
          @if (o['estado'] === 'pendiente' && puedeLogistica()) {
            <button class="btn btn-peligro" type="button" (click)="anular(o['id'])">Anular</button>
          }
          <button class="btn" type="button" (click)="detalle.set(null)">Cerrar</button>
        </div>
      </div>
    }
  `,
})
export class LogisticaPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'ordenes' | 'proveedores' | 'requerimientos'>('ordenes');
  readonly ordenes = signal<Fila[]>([]);
  readonly proveedores = signal<Fila[]>([]);
  readonly requerimientos = signal<Fila[]>([]);
  readonly requerimientoModal = signal(false);
  readonly productos = signal<Fila[]>([]);
  readonly filtroEstado = signal('');
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalOrden = signal(false);
  readonly proveedorModal = signal(false);
  readonly proveedorEditId = signal<number | null>(null);
  readonly detalle = signal<Fila | null>(null);

  readonly puedeLogistica = computed(() => this.erp.puede('LOGISTICA'));
  readonly puedeRecepcion = computed(() => this.erp.puede('LOGISTICA', 'ALMACEN'));
  readonly puedeAprobar = computed(() => this.erp.puede('GERENCIA'));

  ordenForm = { proveedorId: 0, observacion: '', lineas: [] as LineaCompraForm[] };
  proveedorForm = { ruc: '', nombre: '', contacto: '', telefono: '', email: '' };
  requerimientoForm = { descripcion: '', area: '', montoEstimado: 0 };

  ngOnInit(): void {
    this.cargarTodo();
  }

  cargarTodo(): void {
    this.cargarOrdenes();
    forkJoin({
      proveedores: this.erp.get<Fila[]>('/api/proveedores'),
      productos: this.erp.get<Fila[]>('/api/productos'),
    }).subscribe({
      next: ({ proveedores, productos }) => {
        this.proveedores.set(proveedores);
        this.productos.set(productos);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarOrdenes(): void {
    this.erp.get<Fila[]>('/api/ordenes-compra', { estado: this.filtroEstado() || null }).subscribe({
      next: (filas) => this.ordenes.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarRequerimientos(): void {
    this.erp.get<Fila[]>('/api/requerimientos').subscribe({
      next: (filas) => this.requerimientos.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  abrirRequerimiento(): void {
    this.requerimientoForm = { descripcion: '', area: 'Mantenimiento', montoEstimado: 0 };
    this.requerimientoModal.set(true);
  }

  crearRequerimiento(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/requerimientos', this.requerimientoForm).subscribe({
      next: (r) => {
        this.guardando.set(false);
        this.requerimientoModal.set(false);
        this.mostrar(`Requerimiento ${r['numero']} registrado; pendiente de aprobación.`);
        this.cargarRequerimientos();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  decidirRequerimiento(id: number, decision: 'aprobar' | 'rechazar'): void {
    const motivo = decision === 'rechazar' ? (window.prompt('Motivo del rechazo:') ?? '') : '';
    if (decision === 'rechazar' && !motivo.trim()) return;
    this.erp.post<Fila>(`/api/requerimientos/${id}/decidir`, { decision, motivo }).subscribe({
      next: (r) => { this.mostrar(`Requerimiento ${r['numero']}: ${this.estado(r['estado'])}.`); this.cargarRequerimientos(); },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirNuevaOrden(): void {
    const primerProducto = this.productos()[0];
    this.ordenForm = {
      proveedorId: Number(this.proveedores()[0]?.['id'] ?? 0),
      observacion: '',
      lineas: [{ productoId: Number(primerProducto?.['id'] ?? 0), cantidad: 1, costoUnitario: Number(primerProducto?.['costo'] ?? 0) }],
    };
    this.modalOrden.set(true);
  }

  agregarLinea(): void {
    const primerProducto = this.productos()[0];
    this.ordenForm.lineas.push({ productoId: Number(primerProducto?.['id'] ?? 0), cantidad: 1, costoUnitario: Number(primerProducto?.['costo'] ?? 0) });
  }

  actualizarCosto(linea: LineaCompraForm): void {
    const producto = this.productos().find((p) => Number(p['id']) === Number(linea.productoId));
    if (producto) linea.costoUnitario = Number(producto['costo']);
  }

  subtotalFormulario(): number {
    return this.ordenForm.lineas.reduce((suma, l) => suma + Math.max(0, Number(l.cantidad) || 0) * Math.max(0, Number(l.costoUnitario) || 0), 0);
  }

  crearOrden(): void {
    if (this.guardando()) return;
    const lineas = this.ordenForm.lineas
      .filter((l) => Number(l.productoId) > 0 && Number(l.cantidad) > 0)
      .map((l) => ({ productoId: Number(l.productoId), cantidad: Number(l.cantidad), costoUnitario: Number(l.costoUnitario) }));
    if (!lineas.length) {
      this.mostrar('Agrega al menos una línea válida.', true);
      return;
    }
    this.guardando.set(true);
    this.erp.post<Fila>('/api/ordenes-compra', { proveedorId: Number(this.ordenForm.proveedorId), observacion: this.ordenForm.observacion, lineas }).subscribe({
      next: (orden) => {
        this.guardando.set(false);
        this.modalOrden.set(false);
        this.mostrar(`Orden ${orden['numero']} creada.`);
        this.cargarOrdenes();
        this.detalle.set(orden);
      },
      error: (error) => {
        this.guardando.set(false);
        this.mostrar(this.erp.mensajeError(error), true);
      },
    });
  }

  verOrden(id: number): void {
    this.erp.get<Fila>(`/api/ordenes-compra/${id}`).subscribe({
      next: (orden) => this.detalle.set(orden),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  recibir(id: number): void {
    this.erp.post<Fila>(`/api/ordenes-compra/${id}/recibir`, { almacenId: 1 }).subscribe({
      next: (orden) => {
        this.mostrar(`Orden ${orden['numero']} recibida; el stock fue actualizado.`);
        this.cargarOrdenes();
        if (this.detalle()) this.detalle.set(orden);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  anular(id: number): void {
    this.erp.post<Fila>(`/api/ordenes-compra/${id}/anular`).subscribe({
      next: (orden) => {
        this.mostrar(`Orden ${orden['numero']} anulada.`);
        this.cargarOrdenes();
        if (this.detalle()) this.detalle.set(orden);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  abrirProveedor(proveedor?: Fila): void {
    if (proveedor) {
      this.proveedorEditId.set(Number(proveedor['id']));
      this.proveedorForm = {
        ruc: proveedor['ruc'] ?? '', nombre: proveedor['nombre'] ?? '', contacto: proveedor['contacto'] ?? '',
        telefono: proveedor['telefono'] ?? '', email: proveedor['email'] ?? '',
      };
    } else {
      this.proveedorEditId.set(null);
      this.proveedorForm = { ruc: '', nombre: '', contacto: '', telefono: '', email: '' };
    }
    this.proveedorModal.set(true);
  }

  cerrarProveedor(): void {
    this.proveedorModal.set(false);
  }

  guardarProveedor(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    const id = this.proveedorEditId();
    const peticion = id ? this.erp.put<Fila>(`/api/proveedores/${id}`, this.proveedorForm) : this.erp.post<Fila>('/api/proveedores', this.proveedorForm);
    peticion.subscribe({
      next: (proveedor) => {
        this.guardando.set(false);
        this.proveedorModal.set(false);
        this.mostrar(`Proveedor ${proveedor['nombre']} guardado.`);
        this.cargarTodo();
      },
      error: (error) => {
        this.guardando.set(false);
        this.mostrar(this.erp.mensajeError(error), true);
      },
    });
  }
}
