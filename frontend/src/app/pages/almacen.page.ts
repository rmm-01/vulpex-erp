import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-almacen',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Almacén e inventario</h1>
        <p>Stock por almacén, kardex valorizado, ajustes y transferencias</p>
      </div>
      <div class="acciones">
        @if (tab() === 'stock' && puedeAlmacen()) {
          <button class="btn" type="button" (click)="abrirTransferencia()">Transferir stock</button>
          <button class="btn btn-primario" type="button" (click)="abrirMovimiento()">+ Movimiento</button>
        }
        @if (tab() === 'productos' && puedeCatalogo()) {
          <button class="btn btn-primario" type="button" (click)="abrirProducto()">+ Nuevo producto</button>
        }
      </div>
    </header>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'stock'" type="button" (click)="tab.set('stock')">Stock</button>
      <button class="tab" [class.activo]="tab() === 'movimientos'" type="button" (click)="tab.set('movimientos'); cargarMovimientos()">Movimientos / Kardex</button>
      <button class="tab" [class.activo]="tab() === 'lotes'" type="button" (click)="tab.set('lotes'); cargarLotes()">Lotes y vencimientos</button>
      <button class="tab" [class.activo]="tab() === 'productos'" type="button" (click)="tab.set('productos')">Productos</button>
    </div>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    @if (tab() === 'stock') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Existencias por almacén</h2>
          <div class="filtros">
            <select [ngModel]="filtroAlmacen()" (ngModelChange)="filtroAlmacen.set($event); cargarStock()">
              <option value="">Todos los almacenes</option>
              @for (a of almacenes(); track a['id']) { <option [ngValue]="a['id']">{{ a['nombre'] }}</option> }
            </select>
            <input type="search" placeholder="Buscar producto…" [ngModel]="busqueda()" (ngModelChange)="busqueda.set($event); cargarStock()" />
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Código</th><th>Producto</th><th>Categoría</th><th>Almacén</th><th class="num">Stock</th><th class="num">Mínimo</th><th class="num">Costo prom.</th><th class="num">Valor</th><th>Estado</th></tr></thead>
            <tbody>
              @for (s of stock(); track s['id']) {
                <tr>
                  <td class="mono">{{ s['codigo'] }}</td>
                  <td class="principal">{{ s['producto'] }}</td>
                  <td>{{ s['categoria'] }}</td>
                  <td>{{ s['almacen'] }}</td>
                  <td class="num">{{ num(s['cantidad'], 1) }} {{ s['unidad'] }}</td>
                  <td class="num">{{ num(s['stockMinimo'], 1) }}</td>
                  <td class="num">{{ money(s['costoPromedio']) }}</td>
                  <td class="num">{{ money(s['valorCosto']) }}</td>
                  <td>
                    @if (s['bajoMinimo']) { <span class="badge rojo">Stock bajo</span> } @else { <span class="badge verde">Normal</span> }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="vacio">Sin existencias para el filtro.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'lotes') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Lotes y vencimientos</h2>
          <div class="filtros">
            <label class="inline-check"><input type="checkbox" [ngModel]="soloPorVencer()" (ngModelChange)="soloPorVencer.set($event); cargarLotes()" /> Solo por vencer (30 días)</label>
            <button class="btn btn-sm" type="button" (click)="cargarLotes()">Actualizar</button>
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Código</th><th>Producto</th><th>Almacén</th><th class="num">Cantidad</th><th class="num">Costo unit.</th><th class="num">Valor</th><th>Ingreso</th><th>Vencimiento</th><th class="num">Días</th><th>Estado</th></tr></thead>
            <tbody>
              @for (l of lotes(); track l['id']) {
                <tr>
                  <td class="mono principal">{{ l['codigo'] }}</td>
                  <td>{{ l['producto'] }}<br><span class="secundario mono">{{ l['productoCodigo'] }}</span></td>
                  <td>{{ l['almacen'] }}</td>
                  <td class="num">{{ num(l['cantidad'], 1) }}</td>
                  <td class="num">{{ money(l['costoUnitario']) }}</td>
                  <td class="num">{{ money(l['valor']) }}</td>
                  <td>{{ fecha(l['fechaIngreso']) }}</td>
                  <td>{{ fecha(l['fechaVencimiento']) }}</td>
                  <td class="num">{{ l['diasParaVencer'] ?? '-' }}</td>
                  <td>@if (l['porVencer']) { <span class="badge rojo">Por vencer</span> } @else { <span class="badge verde">Vigente</span> }</td>
                </tr>
              } @empty {
                <tr><td colspan="10" class="vacio">Sin lotes para el filtro seleccionado.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'movimientos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Kardex de movimientos</h2><button class="btn btn-sm" type="button" (click)="cargarMovimientos()">Actualizar</button></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>ID</th><th>Fecha</th><th>Producto</th><th>Almacén</th><th>Tipo</th><th class="num">Cantidad</th><th class="num">Costo unit.</th><th>Motivo</th><th>Referencia</th><th>Usuario</th></tr></thead>
            <tbody>
              @for (m of movimientos(); track m['id']) {
                <tr>
                  <td class="mono">#{{ m['id'] }}</td>
                  <td>{{ fecha(m['fecha']) }}</td>
                  <td>{{ m['producto'] }}<br><span class="secundario mono">{{ m['codigo'] }}</span></td>
                  <td>{{ m['almacen'] }}</td>
                  <td><span class="badge {{ badge(m['tipo']) }}">{{ estado(m['tipo']) }}</span></td>
                  <td class="num">{{ num(m['cantidad'], 1) }}</td>
                  <td class="num">{{ money(m['costoUnitario']) }}</td>
                  <td>{{ m['motivo'] }}</td>
                  <td class="mono">{{ m['referencia'] }}</td>
                  <td>{{ m['usuario'] || '—' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="10" class="vacio">Sin movimientos registrados.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'productos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Catálogo de productos</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Código</th><th>Producto</th><th>Categoría</th><th>Unidad</th><th class="num">Precio venta</th><th class="num">Costo</th><th class="num">Stock mín.</th><th class="num">Stock total</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (p of productos(); track p['id']) {
                <tr>
                  <td class="mono">{{ p['codigo'] }}</td>
                  <td class="principal">{{ p['nombre'] }}</td>
                  <td>{{ p['categoria'] }}</td>
                  <td>{{ p['unidad'] }}</td>
                  <td class="num">{{ money(p['precio']) }}</td>
                  <td class="num">{{ money(p['costo']) }}</td>
                  <td class="num">{{ num(p['stockMinimo'], 1) }}</td>
                  <td class="num principal">{{ num(p['stockTotal'], 1) }}</td>
                  <td>
                    @if (puedeCatalogo()) { <button class="btn btn-sm" type="button" (click)="abrirProducto(p)">Editar</button> }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalMovimiento()) {
      <div class="modal-fondo" (click)="modalMovimiento.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Registrar movimiento de stock</h2><p>Entrada, salida o ajuste por conteo físico</p></div>
          <button class="btn-cerrar" type="button" (click)="modalMovimiento.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo ancho-total">
              <span>Producto</span>
              <select [(ngModel)]="movimientoForm.productoId">
                @for (p of productos(); track p['id']) { <option [ngValue]="p['id']">{{ p['codigo'] }} · {{ p['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo">
              <span>Almacén</span>
              <select [(ngModel)]="movimientoForm.almacenId">
                @for (a of almacenes(); track a['id']) { <option [ngValue]="a['id']">{{ a['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo">
              <span>Tipo</span>
              <select [(ngModel)]="movimientoForm.tipo">
                <option value="entrada">Entrada</option>
                <option value="salida">Salida</option>
                <option value="ajuste">Ajuste (stock final)</option>
              </select>
            </label>
            <label class="campo">
              <span>Cantidad</span>
              <input type="number" min="0" step="0.01" [(ngModel)]="movimientoForm.cantidad" />
            </label>
            <label class="campo"><span>Costo unitario (opcional)</span><input type="number" min="0" step="0.01" [(ngModel)]="movimientoForm.costoUnitario" /></label>
            <label class="campo ancho-total"><span>Motivo</span><input type="text" [(ngModel)]="movimientoForm.motivo" placeholder="Ej. compra directa, consumo de planta, conteo físico" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalMovimiento.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarMovimiento()">Registrar</button>
        </div>
      </div>
    }

    @if (modalTransferencia()) {
      <div class="modal-fondo" (click)="modalTransferencia.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Transferencia entre almacenes</h2><p>Genera salida y entrada en una sola transacción</p></div>
          <button class="btn-cerrar" type="button" (click)="modalTransferencia.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo ancho-total">
              <span>Producto</span>
              <select [(ngModel)]="transferenciaForm.productoId">
                @for (p of productos(); track p['id']) { <option [ngValue]="p['id']">{{ p['codigo'] }} · {{ p['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo">
              <span>Almacén origen</span>
              <select [(ngModel)]="transferenciaForm.almacenOrigenId">
                @for (a of almacenes(); track a['id']) { <option [ngValue]="a['id']">{{ a['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo">
              <span>Almacén destino</span>
              <select [(ngModel)]="transferenciaForm.almacenDestinoId">
                @for (a of almacenes(); track a['id']) { <option [ngValue]="a['id']">{{ a['nombre'] }}</option> }
              </select>
            </label>
            <label class="campo"><span>Cantidad</span><input type="number" min="0.01" step="0.01" [(ngModel)]="transferenciaForm.cantidad" /></label>
            <label class="campo"><span>Motivo</span><input type="text" [(ngModel)]="transferenciaForm.motivo" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalTransferencia.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarTransferencia()">Transferir</button>
        </div>
      </div>
    }

    @if (modalProducto()) {
      <div class="modal-fondo" (click)="modalProducto.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ productoEditId() ? 'Editar producto' : 'Nuevo producto' }}</h2><p>Catálogo maestro de productos</p></div>
          <button class="btn-cerrar" type="button" (click)="modalProducto.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Código</span><input type="text" [(ngModel)]="productoForm.codigo" /></label>
            <label class="campo"><span>Nombre</span><input type="text" [(ngModel)]="productoForm.nombre" /></label>
            <label class="campo"><span>Categoría</span><input type="text" [(ngModel)]="productoForm.categoria" /></label>
            <label class="campo"><span>Unidad</span><input type="text" [(ngModel)]="productoForm.unidad" /></label>
            <label class="campo"><span>Precio venta</span><input type="number" min="0" step="0.01" [(ngModel)]="productoForm.precio" /></label>
            <label class="campo"><span>Costo</span><input type="number" min="0" step="0.01" [(ngModel)]="productoForm.costo" /></label>
            <label class="campo"><span>Stock mínimo</span><input type="number" min="0" step="0.01" [(ngModel)]="productoForm.stockMinimo" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalProducto.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarProducto()">Guardar</button>
        </div>
      </div>
    }
  `,
})
export class AlmacenPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'stock' | 'movimientos' | 'productos' | 'lotes'>('stock');
  readonly stock = signal<Fila[]>([]);
  readonly movimientos = signal<Fila[]>([]);
  readonly productos = signal<Fila[]>([]);
  readonly lotes = signal<Fila[]>([]);
  readonly soloPorVencer = signal(false);
  readonly almacenes = signal<Fila[]>([]);
  readonly filtroAlmacen = signal<string | number>('');
  readonly busqueda = signal('');
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalMovimiento = signal(false);
  readonly modalTransferencia = signal(false);
  readonly modalProducto = signal(false);
  readonly productoEditId = signal<number | null>(null);

  readonly puedeAlmacen = computed(() => this.erp.puede('ALMACEN'));
  readonly puedeCatalogo = computed(() => this.erp.puede('ALMACEN', 'LOGISTICA'));

  movimientoForm = { productoId: 0, almacenId: 0, tipo: 'entrada', cantidad: 1, costoUnitario: null as number | null, motivo: '' };
  transferenciaForm = { productoId: 0, almacenOrigenId: 0, almacenDestinoId: 0, cantidad: 1, motivo: '' };
  productoForm = { codigo: '', nombre: '', categoria: '', unidad: 'und', precio: 0, costo: 0, stockMinimo: 0 };

  ngOnInit(): void {
    forkJoin({
      productos: this.erp.get<Fila[]>('/api/productos'),
      almacenes: this.erp.get<Fila[]>('/api/almacenes'),
    }).subscribe({
      next: ({ productos, almacenes }) => {
        this.productos.set(productos);
        this.almacenes.set(almacenes);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
    this.cargarStock();
  }

  cargarStock(): void {
    this.erp.get<Fila[]>('/api/stock', { almacenId: this.filtroAlmacen() || null, q: this.busqueda() || null }).subscribe({
      next: (filas) => this.stock.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarMovimientos(): void {
    this.erp.get<Fila[]>('/api/stock/movimientos', { limite: 200 }).subscribe({
      next: (filas) => this.movimientos.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarLotes(): void {
    this.erp.get<Fila[]>('/api/stock/lotes', { porVencer: this.soloPorVencer() ? true : null }).subscribe({
      next: (filas) => this.lotes.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  private primerProductoId(): number {
    return Number(this.productos()[0]?.['id'] ?? 0);
  }

  private primerAlmacenId(): number {
    return Number(this.almacenes()[0]?.['id'] ?? 0);
  }

  abrirMovimiento(): void {
    this.movimientoForm = { productoId: this.primerProductoId(), almacenId: this.primerAlmacenId(), tipo: 'entrada', cantidad: 1, costoUnitario: null, motivo: '' };
    this.modalMovimiento.set(true);
  }

  abrirTransferencia(): void {
    const almacenes = this.almacenes();
    this.transferenciaForm = {
      productoId: this.primerProductoId(),
      almacenOrigenId: Number(almacenes[0]?.['id'] ?? 0),
      almacenDestinoId: Number(almacenes[1]?.['id'] ?? almacenes[0]?.['id'] ?? 0),
      cantidad: 1,
      motivo: 'Traslado entre almacenes',
    };
    this.modalTransferencia.set(true);
  }

  guardarMovimiento(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/stock/movimientos', {
      productoId: Number(this.movimientoForm.productoId), almacenId: Number(this.movimientoForm.almacenId),
      tipo: this.movimientoForm.tipo, cantidad: Number(this.movimientoForm.cantidad),
      costoUnitario: this.movimientoForm.costoUnitario ? Number(this.movimientoForm.costoUnitario) : null,
      motivo: this.movimientoForm.motivo,
    }).subscribe({
      next: () => {
        this.guardando.set(false);
        this.modalMovimiento.set(false);
        this.mostrar('Movimiento registrado; stock actualizado.');
        this.cargarStock();
      },
      error: (error) => {
        this.guardando.set(false);
        this.mostrar(this.erp.mensajeError(error), true);
      },
    });
  }

  guardarTransferencia(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/stock/transferir', {
      productoId: Number(this.transferenciaForm.productoId), almacenOrigenId: Number(this.transferenciaForm.almacenOrigenId),
      almacenDestinoId: Number(this.transferenciaForm.almacenDestinoId), cantidad: Number(this.transferenciaForm.cantidad), motivo: this.transferenciaForm.motivo,
    }).subscribe({
      next: (respuesta) => {
        this.guardando.set(false);
        this.modalTransferencia.set(false);
        this.mostrar(`Transferencia ${respuesta['referencia']} registrada.`);
        this.cargarStock();
      },
      error: (error) => {
        this.guardando.set(false);
        this.mostrar(this.erp.mensajeError(error), true);
      },
    });
  }

  abrirProducto(producto?: Fila): void {
    if (producto) {
      this.productoEditId.set(Number(producto['id']));
      this.productoForm = {
        codigo: producto['codigo'] ?? '', nombre: producto['nombre'] ?? '', categoria: producto['categoria'] ?? '',
        unidad: producto['unidad'] ?? 'und', precio: Number(producto['precio'] ?? 0), costo: Number(producto['costo'] ?? 0),
        stockMinimo: Number(producto['stockMinimo'] ?? 0),
      };
    } else {
      this.productoEditId.set(null);
      this.productoForm = { codigo: '', nombre: '', categoria: '', unidad: 'und', precio: 0, costo: 0, stockMinimo: 0 };
    }
    this.modalProducto.set(true);
  }

  guardarProducto(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    const id = this.productoEditId();
    const peticion = id ? this.erp.put<Fila>(`/api/productos/${id}`, this.productoForm) : this.erp.post<Fila>('/api/productos', this.productoForm);
    peticion.subscribe({
      next: (producto) => {
        this.guardando.set(false);
        this.modalProducto.set(false);
        this.mostrar(`Producto ${producto['nombre']} guardado.`);
        this.erp.get<Fila[]>('/api/productos').subscribe((filas) => this.productos.set(filas));
      },
      error: (error) => {
        this.guardando.set(false);
        this.mostrar(this.erp.mensajeError(error), true);
      },
    });
  }
}
