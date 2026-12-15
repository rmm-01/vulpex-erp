import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

interface LineaForm {
  productoId: number;
  cantidad: number;
  precioUnitario: number;
}

@Component({
  selector: 'app-comercial',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Comercial</h1>
        <p>Clientes, pedidos de venta, despachos y facturación interna</p>
      </div>
      <div class="acciones">
        @if (tab() === 'pedidos' && puedeComercial()) {
          <button class="btn btn-primario" type="button" (click)="abrirNuevoPedido()">+ Nuevo pedido</button>
        }
        @if (tab() === 'clientes' && puedeComercial()) {
          <button class="btn btn-primario" type="button" (click)="abrirCliente()">+ Nuevo cliente</button>
        }
      </div>
    </header>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'pedidos'" type="button" (click)="tab.set('pedidos')">Pedidos de venta</button>
      <button class="tab" [class.activo]="tab() === 'clientes'" type="button" (click)="tab.set('clientes')">Clientes</button>
      <button class="tab" [class.activo]="tab() === 'devoluciones'" type="button" (click)="tab.set('devoluciones'); cargarDevoluciones()">Devoluciones</button>
    </div>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    @if (tab() === 'pedidos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Pedidos registrados</h2>
          <div class="filtros">
            <select [ngModel]="filtroEstado()" (ngModelChange)="filtroEstado.set($event); cargarPedidos()">
              <option value="">Todos los estados</option>
              <option value="borrador">Borrador</option>
              <option value="confirmado">Confirmado</option>
              <option value="despachado">Despachado</option>
              <option value="anulado">Anulado</option>
            </select>
            <button class="btn btn-sm" type="button" (click)="cargarPedidos()">Actualizar</button>
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead>
              <tr><th>Número</th><th>Cliente</th><th>Fecha</th><th>Estado</th><th class="num">Líneas</th><th class="num">Subtotal</th><th class="num">IGV</th><th class="num">Total</th><th>Acciones</th></tr>
            </thead>
            <tbody>
              @for (p of pedidos(); track p['id']) {
                <tr>
                  <td class="mono principal">{{ p['numero'] }}</td>
                  <td>{{ p['cliente'] }}<br><span class="secundario">{{ p['creadoPor'] }}</span></td>
                  <td>{{ fecha(p['fecha']) }}</td>
                  <td><span class="badge {{ badge(p['estado']) }}">{{ estado(p['estado']) }}</span></td>
                  <td class="num">{{ p['cantidadLineas'] }}</td>
                  <td class="num">{{ money(p['subtotal']) }}</td>
                  <td class="num">{{ money(p['igv']) }}</td>
                  <td class="num principal">{{ money(p['total']) }}</td>
                  <td>
                    <div class="acciones-celda">
                      <button class="btn btn-sm" type="button" (click)="verPedido(p['id'])">Ver</button>
                      @if (p['estado'] === 'borrador' && puedeComercial()) {
                        <button class="btn btn-sm btn-exito" type="button" (click)="accionPedido(p['id'], 'confirmar')">Confirmar</button>
                      }
                      @if (p['estado'] === 'confirmado' && puedeDespachar()) {
                        <button class="btn btn-sm btn-exito" type="button" (click)="accionPedido(p['id'], 'despachar')">Despachar</button>
                      }
                      @if ((p['estado'] === 'borrador' || p['estado'] === 'confirmado') && puedeComercial()) {
                        <button class="btn btn-sm btn-peligro" type="button" (click)="accionPedido(p['id'], 'anular')">Anular</button>
                      }
                    </div>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="vacio">No hay pedidos para el filtro seleccionado.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else if (tab() === 'clientes') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Cartera de clientes</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Documento</th><th>Cliente</th><th>Contacto</th><th>Teléfono</th><th>Email</th><th>Dirección</th><th>Estado</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (c of clientes(); track c['id']) {
                <tr>
                  <td class="mono">{{ c['documento'] }}</td>
                  <td class="principal">{{ c['nombre'] }}</td>
                  <td>{{ c['contacto'] }}</td>
                  <td>{{ c['telefono'] }}</td>
                  <td>{{ c['email'] }}</td>
                  <td>{{ c['direccion'] }}</td>
                  <td><span class="badge {{ badge(c['activo'] ? 'activo' : 'inactivo') }}">{{ c['activo'] ? 'Activo' : 'Inactivo' }}</span></td>
                  <td>
                    @if (puedeComercial()) {
                      <button class="btn btn-sm" type="button" (click)="abrirCliente(c)">Editar</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'devoluciones') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Devoluciones de ventas</h2><button class="btn btn-sm" type="button" (click)="cargarDevoluciones()">Actualizar</button></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Pedido</th><th>Producto</th><th class="num">Cantidad</th><th>Motivo</th><th class="num">Monto</th><th>Fecha</th><th>Usuario</th></tr></thead>
            <tbody>
              @for (d of devoluciones(); track d['id']) {
                <tr>
                  <td class="mono principal">{{ d['pedidoNumero'] }}</td>
                  <td>{{ d['producto'] }}</td>
                  <td class="num">{{ num(d['cantidad'], 1) }}</td>
                  <td>{{ d['motivo'] }}</td>
                  <td class="num">{{ money(d['monto']) }}</td>
                  <td>{{ fecha(d['fecha']) }}</td>
                  <td>{{ d['usuario'] || '-' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="vacio">Sin devoluciones registradas.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalDevolucion()) {
      <div class="modal-fondo" (click)="modalDevolucion.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Registrar devolución</h2><p>Pedido {{ devolucionForm.pedidoNumero }} · reingresa stock y genera nota de crédito si hay comprobante</p></div>
          <button class="btn-cerrar" type="button" (click)="modalDevolucion.set(false)">×</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo ancho-total"><span>Producto</span>
              <select [(ngModel)]="devolucionForm.productoId">
                @for (l of devolucionForm.lineas; track l['productoId']) {
                  <option [ngValue]="l['productoId']">{{ l['producto'] }} ({{ l['cantidad'] }} {{ l['unidad'] }})</option>
                }
              </select>
            </label>
            <label class="campo"><span>Cantidad</span><input type="number" min="0.01" step="0.01" [(ngModel)]="devolucionForm.cantidad" /></label>
            <label class="campo ancho-total"><span>Motivo</span><input type="text" [(ngModel)]="devolucionForm.motivo" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalDevolucion.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarDevolucion()">Registrar</button>
        </div>
      </div>
    }

    @if (modalPedido()) {
      <div class="modal-fondo" (click)="cerrarModales()"></div>
      <div class="modal modal-ancho">
        <div class="modal-cabecera">
          <div><h2>Nuevo pedido de venta</h2><p>El pedido se crea en borrador; luego se confirma, despacha y factura.</p></div>
          <button class="btn-cerrar" type="button" (click)="cerrarModales()">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo">
              <span>Cliente</span>
              <select [(ngModel)]="pedidoForm.clienteId">
                @for (c of clientes(); track c['id']) { <option [ngValue]="c['id']">{{ c['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo ancho-total">
              <span>Observación</span>
              <input type="text" [(ngModel)]="pedidoForm.observacion" placeholder="Detalle de la venta" />
            </label>
          </div>
          <div>
            <p class="subtitulo">Líneas del pedido</p>
            @for (linea of pedidoForm.lineas; track $index) {
              <div class="fila-linea">
                <label class="campo">
                  <span>Producto</span>
                  <select [(ngModel)]="linea.productoId" (ngModelChange)="actualizarPrecio(linea)">
                    <option [ngValue]="0">Seleccionar…</option>
                    @for (prod of productos(); track prod['id']) {
                      <option [ngValue]="prod['id']">{{ prod['codigo'] }} · {{ prod['nombre'] }}</option>
                    }
                  </select>
                </label>
                <label class="campo">
                  <span>Cantidad</span>
                  <input type="number" min="0.01" step="0.01" [(ngModel)]="linea.cantidad" />
                </label>
                <label class="campo">
                  <span>Precio unit. (USD)</span>
                  <input type="number" min="0" step="0.01" [(ngModel)]="linea.precioUnitario" />
                </label>
                <button class="btn btn-sm btn-peligro" type="button" (click)="quitarLinea($index)" [disabled]="pedidoForm.lineas.length === 1">Quitar</button>
              </div>
            }
            <button class="btn btn-sm" type="button" (click)="agregarLinea()">+ Agregar línea</button>
          </div>
          <div class="resumen-linea"><span>Subtotal</span><strong class="principal">{{ money(subtotalFormulario()) }}</strong></div>
          <div class="resumen-linea"><span>IGV (18%)</span><strong>{{ money(subtotalFormulario() * 0.18) }}</strong></div>
          <div class="resumen-linea"><span>Total</span><strong class="principal">{{ money(subtotalFormulario() * 1.18) }}</strong></div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="cerrarModales()">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="crearPedido()">Guardar pedido</button>
        </div>
      </div>
    }

    @if (clienteModal()) {
      <div class="modal-fondo" (click)="cerrarModales()"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ clienteEditId() ? 'Editar cliente' : 'Nuevo cliente' }}</h2><p>Datos maestros del cliente</p></div>
          <button class="btn-cerrar" type="button" (click)="cerrarModales()">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Documento / RUC</span><input type="text" [(ngModel)]="clienteForm.documento" /></label>
            <label class="campo"><span>Nombre / Razón social</span><input type="text" [(ngModel)]="clienteForm.nombre" /></label>
            <label class="campo"><span>Contacto</span><input type="text" [(ngModel)]="clienteForm.contacto" /></label>
            <label class="campo"><span>Teléfono</span><input type="text" [(ngModel)]="clienteForm.telefono" /></label>
            <label class="campo"><span>Email</span><input type="email" [(ngModel)]="clienteForm.email" /></label>
            <label class="campo"><span>Dirección</span><input type="text" [(ngModel)]="clienteForm.direccion" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="cerrarModales()">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarCliente()">Guardar</button>
        </div>
      </div>
    }

    @if (detalle(); as p) {
      <div class="modal-fondo" (click)="detalle.set(null)"></div>
      <div class="modal modal-ancho">
        <div class="modal-cabecera">
          <div><h2>{{ p['numero'] }} · {{ p['cliente'] }}</h2><p>{{ fecha(p['fecha']) }} · {{ p['observacion'] || 'Sin observación' }}</p></div>
          <button class="btn-cerrar" type="button" (click)="detalle.set(null)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="detalle-grid">
            <div class="detalle-item"><span>Estado</span><strong><span class="badge {{ badge(p['estado']) }}">{{ estado(p['estado']) }}</span></strong></div>
            <div class="detalle-item"><span>Subtotal</span><strong>{{ money(p['subtotal']) }}</strong></div>
            <div class="detalle-item"><span>IGV</span><strong>{{ money(p['igv']) }}</strong></div>
            <div class="detalle-item"><span>Total</span><strong>{{ money(p['total']) }}</strong></div>
          </div>
          <div class="tabla-card">
            <div class="tabla-envoltorio">
              <table class="tabla">
                <thead><tr><th>Producto</th><th class="num">Cantidad</th><th class="num">Precio</th><th class="num">Subtotal</th></tr></thead>
                <tbody>
                  @for (l of p['lineas']; track l['id']) {
                    <tr><td>{{ l['producto'] }}<br><span class="secundario mono">{{ l['codigo'] }}</span></td><td class="num">{{ num(l['cantidad'], 1) }} {{ l['unidad'] }}</td><td class="num">{{ money(l['precioUnitario']) }}</td><td class="num">{{ money(l['subtotal']) }}</td></tr>
                  }
                </tbody>
              </table>
            </div>
          </div>
          @if (p['comprobantes']?.length) {
            <div>
              <p class="subtitulo">Comprobantes vinculados</p>
              @for (c of p['comprobantes']; track c['id']) {
                <div class="resumen-linea">
                  <span>{{ c['tipo'] }} {{ c['serie'] }}-{{ c['numero'] }}</span>
                  <span><span class="badge {{ badge(c['estado']) }}">{{ estado(c['estado']) }}</span> · {{ money(c['total']) }}</span>
                </div>
              }
            </div>
          }
        </div>
        <div class="modal-pie">
          @if (p['estado'] === 'despachado' && puedeDespachar()) {
            <button class="btn" type="button" (click)="abrirDevolucion(p)">Registrar devolución</button>
          }
          @if (p['estado'] === 'borrador' && puedeComercial()) {
            <button class="btn btn-exito" type="button" (click)="accionPedido(p['id'], 'confirmar')">Confirmar</button>
          }
          @if (p['estado'] === 'confirmado' && puedeDespachar()) {
            <button class="btn btn-exito" type="button" (click)="accionPedido(p['id'], 'despachar')">Despachar</button>
          }
          @if (p['estado'] === 'despachado' && puedeComercial() && !p['comprobantes']?.length) {
            <button class="btn btn-primario" type="button" (click)="facturar(p['id'], 'factura')">Emitir factura</button>
            <button class="btn" type="button" (click)="facturar(p['id'], 'boleta')">Emitir boleta</button>
          }
          @if ((p['estado'] === 'borrador' || p['estado'] === 'confirmado') && puedeComercial()) {
            <button class="btn btn-peligro" type="button" (click)="accionPedido(p['id'], 'anular')">Anular</button>
          }
          <button class="btn" type="button" (click)="detalle.set(null)">Cerrar</button>
        </div>
      </div>
    }
  `,
})
export class ComercialPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'pedidos' | 'clientes' | 'devoluciones'>('pedidos');
  readonly pedidos = signal<Fila[]>([]);
  readonly clientes = signal<Fila[]>([]);
  readonly devoluciones = signal<Fila[]>([]);
  readonly modalDevolucion = signal(false);
  readonly productos = signal<Fila[]>([]);
  readonly filtroEstado = signal('');
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalPedido = signal(false);
  readonly clienteModal = signal(false);
  readonly clienteEditId = signal<number | null>(null);
  readonly detalle = signal<Fila | null>(null);

  readonly puedeComercial = computed(() => this.erp.puede('VENTAS'));
  readonly puedeDespachar = computed(() => this.erp.puede('VENTAS', 'ALMACEN'));

  pedidoForm = { clienteId: 0, observacion: '', lineas: [] as LineaForm[] };
  clienteForm = { documento: '', nombre: '', contacto: '', telefono: '', email: '', direccion: '' };
  devolucionForm = { pedidoId: 0, pedidoNumero: '', productoId: 0, lineas: [] as Fila[], cantidad: 1, motivo: '' };

  ngOnInit(): void {
    this.cargarTodo();
  }

  cargarTodo(): void {
    this.cargarPedidos();
    forkJoin({
      clientes: this.erp.get<Fila[]>('/api/clientes'),
      productos: this.erp.get<Fila[]>('/api/productos'),
    }).subscribe({
      next: ({ clientes, productos }) => {
        this.clientes.set(clientes);
        this.productos.set(productos);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarPedidos(): void {
    this.erp.get<Fila[]>('/api/pedidos-venta', { estado: this.filtroEstado() || null }).subscribe({
      next: (filas) => this.pedidos.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarDevoluciones(): void {
    this.erp.get<Fila[]>('/api/devoluciones').subscribe({
      next: (filas) => this.devoluciones.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  abrirDevolucion(p: Fila): void {
    const lineas = (p['lineas'] ?? []) as Fila[];
    if (!lineas.length) { this.mostrar('El pedido no tiene líneas disponibles.', true); return; }
    this.devolucionForm = {
      pedidoId: Number(p['id']), pedidoNumero: String(p['numero'] ?? ''), productoId: Number(lineas[0]['productoId'] ?? lineas[0]['producto']),
      lineas, cantidad: 1, motivo: '',
    };
    const idProducto = Number(lineas[0]['productoId'] ?? 0);
    if (idProducto) this.devolucionForm.productoId = idProducto;
    this.modalDevolucion.set(true);
  }

  guardarDevolucion(): void {
    if (this.guardando()) return;
    const linea = this.devolucionForm.lineas.find((l) => String(l['productoId']) === String(this.devolucionForm.productoId)) ?? this.devolucionForm.lineas[0];
    if (!linea) return;
    this.guardando.set(true);
    this.erp.post<Fila>(`/api/pedidos-venta/${this.devolucionForm.pedidoId}/devolver`, {
      productoId: Number(linea['productoId'] ?? this.devolucionForm.productoId),
      cantidad: Number(this.devolucionForm.cantidad),
      motivo: this.devolucionForm.motivo,
    }).subscribe({
      next: (d) => {
        this.guardando.set(false);
        this.modalDevolucion.set(false);
        this.mostrar(`Devolución registrada: ${d['cantidad']} de ${d['producto']}.`);
        this.cargarDevoluciones();
        this.verPedido(this.devolucionForm.pedidoId);
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirNuevoPedido(): void {
    const clienteId = Number(this.clientes()[0]?.['id'] ?? 0);
    const linea = this.nuevaLinea();
    this.pedidoForm = { clienteId, observacion: '', lineas: [linea] };
    this.modalPedido.set(true);
  }

  nuevaLinea(): LineaForm {
    const primerProducto = this.productos()[0];
    return { productoId: Number(primerProducto?.['id'] ?? 0), cantidad: 1, precioUnitario: Number(primerProducto?.['precio'] ?? 0) };
  }

  agregarLinea(): void {
    this.pedidoForm.lineas.push(this.nuevaLinea());
  }

  quitarLinea(indice: number): void {
    this.pedidoForm.lineas.splice(indice, 1);
  }

  actualizarPrecio(linea: LineaForm): void {
    const producto = this.productos().find((p) => Number(p['id']) === Number(linea.productoId));
    if (producto) linea.precioUnitario = Number(producto['precio']);
  }

  subtotalFormulario(): number {
    return this.pedidoForm.lineas.reduce((suma, l) => suma + Math.max(0, Number(l.cantidad) || 0) * Math.max(0, Number(l.precioUnitario) || 0), 0);
  }

  crearPedido(): void {
    if (this.guardando()) return;
    const lineas = this.pedidoForm.lineas
      .filter((l) => Number(l.productoId) > 0 && Number(l.cantidad) > 0)
      .map((l) => ({ productoId: Number(l.productoId), cantidad: Number(l.cantidad), precioUnitario: Number(l.precioUnitario) }));
    if (!lineas.length) {
      this.mostrar('Agrega al menos una línea con producto y cantidad.', true);
      return;
    }
    this.guardando.set(true);
    this.erp.post<Fila>('/api/pedidos-venta', { clienteId: Number(this.pedidoForm.clienteId), observacion: this.pedidoForm.observacion, lineas }).subscribe({
      next: (pedido) => {
        this.guardando.set(false);
        this.modalPedido.set(false);
        this.mostrar(`Pedido ${pedido['numero']} creado en borrador.`);
        this.cargarPedidos();
        this.detalle.set(pedido);
      },
      error: (error) => {
        this.guardando.set(false);
        this.mostrar(this.erp.mensajeError(error), true);
      },
    });
  }

  verPedido(id: number): void {
    this.erp.get<Fila>(`/api/pedidos-venta/${id}`).subscribe({
      next: (pedido) => this.detalle.set(pedido),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  accionPedido(id: number, accion: 'confirmar' | 'despachar' | 'anular'): void {
    const peticion = accion === 'despachar' ? this.erp.post<Fila>(`/api/pedidos-venta/${id}/despachar`, { almacenId: 1 }) : this.erp.post<Fila>(`/api/pedidos-venta/${id}/${accion}`);
    peticion.subscribe({
      next: (pedido) => {
        this.mostrar(`Pedido ${pedido['numero']}: ${this.estado(pedido['estado'])}.`);
        this.cargarPedidos();
        if (this.detalle()) this.detalle.set(pedido);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  facturar(id: number, tipo: 'factura' | 'boleta'): void {
    this.erp.post<Fila>(`/api/comprobantes/desde-pedido/${id}`, { tipo }).subscribe({
      next: (comprobante) => {
        this.mostrar(`${comprobante['tipo']} ${comprobante['numeroCompleto']} emitida.`);
        this.cargarPedidos();
        this.verPedido(id);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  abrirCliente(cliente?: Fila): void {
    if (cliente) {
      this.clienteEditId.set(Number(cliente['id']));
      this.clienteForm = {
        documento: cliente['documento'] ?? '', nombre: cliente['nombre'] ?? '', contacto: cliente['contacto'] ?? '',
        telefono: cliente['telefono'] ?? '', email: cliente['email'] ?? '', direccion: cliente['direccion'] ?? '',
      };
    } else {
      this.clienteEditId.set(null);
      this.clienteForm = { documento: '', nombre: '', contacto: '', telefono: '', email: '', direccion: '' };
    }
    this.clienteModal.set(true);
  }

  guardarCliente(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    const id = this.clienteEditId();
    const peticion = id ? this.erp.put<Fila>(`/api/clientes/${id}`, this.clienteForm) : this.erp.post<Fila>('/api/clientes', this.clienteForm);
    peticion.subscribe({
      next: (cliente) => {
        this.guardando.set(false);
        this.clienteModal.set(false);
        this.mostrar(`Cliente ${cliente['nombre']} guardado.`);
        this.cargarTodo();
      },
      error: (error) => {
        this.guardando.set(false);
        this.mostrar(this.erp.mensajeError(error), true);
      },
    });
  }

  cerrarModales(): void {
    this.modalPedido.set(false);
    this.clienteModal.set(false);
  }
}
