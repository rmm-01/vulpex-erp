import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-transporte',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Flota y mantenimiento</h1>
        <p>Vehículos, estado operativo, documentos y órdenes de mantenimiento</p>
      </div>
      <div class="acciones">
        @if (tab() === 'vehiculos' && puedeOperar()) { <button class="btn btn-primario" type="button" (click)="abrirVehiculo()">+ Nuevo vehículo</button> }
        @if (tab() === 'mantenimientos' && puedeOperar()) { <button class="btn btn-primario" type="button" (click)="abrirMantenimiento()">+ Nuevo mantenimiento</button> }
      </div>
    </header>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'vehiculos'" type="button" (click)="tab.set('vehiculos')">Vehículos</button>
      <button class="tab" [class.activo]="tab() === 'mantenimientos'" type="button" (click)="tab.set('mantenimientos')">Mantenimientos</button>
      <button class="tab" [class.activo]="tab() === 'eventos'" type="button" (click)="tab.set('eventos'); cargarEventos()">Eventos de flota</button>
    </div>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    @if (tab() === 'vehiculos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Flota registrada</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Placa</th><th>Tipo</th><th>Marca / Modelo</th><th>Año</th><th>Estado</th><th class="num">Horómetro</th><th>Responsable</th><th>Próx. mant.</th><th>Documento</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (v of vehiculos(); track v['id']) {
                <tr>
                  <td class="mono principal">{{ v['placa'] }}</td>
                  <td>{{ v['tipo'] }}</td>
                  <td>{{ v['marca'] }} {{ v['modelo'] }}</td>
                  <td>{{ v['anio'] }}</td>
                  <td><span class="badge {{ badge(v['estado']) }}">{{ estado(v['estado']) }}</span></td>
                  <td class="num">{{ num(v['horometro'], 1) }}</td>
                  <td>{{ v['responsable'] }}</td>
                  <td>{{ fecha(v['proximoMantenimiento']) }}</td>
                  <td>
                    {{ fecha(v['documentoVence']) }}
                    @if (v['documentoPorVencer']) { <br><span class="badge rojo">Por vencer</span> }
                  </td>
                  <td>
                    @if (puedeOperar()) { <button class="btn btn-sm" type="button" (click)="abrirVehiculo(v)">Editar</button> }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else if (tab() === 'mantenimientos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Órdenes de mantenimiento</h2><button class="btn btn-sm" type="button" (click)="cargarMantenimientos()">Actualizar</button></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>ID</th><th>Vehículo</th><th>Tipo</th><th>Descripción</th><th>Inicio</th><th>Cierre</th><th class="num">Costo</th><th>Estado</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (m of mantenimientos(); track m['id']) {
                <tr>
                  <td class="mono">#{{ m['id'] }}</td>
                  <td class="principal">{{ m['placa'] }}<br><span class="secundario">{{ m['tipoVehiculo'] }}</span></td>
                  <td>{{ estado(m['tipo']) }}</td>
                  <td>{{ m['descripcion'] }}</td>
                  <td>{{ fecha(m['fechaInicio']) }}</td>
                  <td>{{ fecha(m['fechaFin']) }}</td>
                  <td class="num">{{ money(m['costo']) }}</td>
                  <td><span class="badge {{ badge(m['estado']) }}">{{ estado(m['estado']) }}</span></td>
                  <td>
                    @if (m['estado'] === 'abierto' && puedeOperar()) {
                      <button class="btn btn-sm btn-exito" type="button" (click)="abrirCierre(m)">Cerrar</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'eventos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Eventos de flota</h2><button class="btn btn-sm" type="button" (click)="cargarEventos()">Actualizar</button></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Fecha</th><th>Vehículo</th><th>Tipo</th><th>Detalle</th><th class="num">Galones</th><th class="num">Importe</th><th class="num">Horómetro</th><th>Conforme</th><th>Usuario</th></tr></thead>
            <tbody>
              @for (e of eventos(); track e['id']) {
                <tr>
                  <td>{{ fecha(e['fecha']) }}</td>
                  <td class="mono principal">{{ e['placa'] }}</td>
                  <td><span class="badge {{ badge(e['tipo'] === 'checklist' ? 'info' : e['tipo'] === 'combustible' ? 'pendiente' : 'activo') }}">{{ estado(e['tipo']) }}</span></td>
                  <td>{{ e['detalle'] || '-' }}</td>
                  <td class="num">{{ e['galones'] ? num(e['galones'], 1) : '-' }}</td>
                  <td class="num">{{ e['importe'] ? money(e['importe']) : '-' }}</td>
                  <td class="num">{{ e['horometro'] ? num(e['horometro'], 1) : '-' }}</td>
                  <td><span class="badge {{ e['conforme'] ? 'verde' : 'rojo' }}">{{ e['conforme'] ? 'Sí' : 'No' }}</span></td>
                  <td>{{ e['usuario'] || '-' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="vacio">Sin eventos de flota registrados.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalVehiculo()) {
      <div class="modal-fondo" (click)="modalVehiculo.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ vehiculoEditId() ? 'Editar vehículo' : 'Nuevo vehículo' }}</h2><p>Datos de flota y próximos vencimientos</p></div>
          <button class="btn-cerrar" type="button" (click)="modalVehiculo.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Placa</span><input type="text" [(ngModel)]="vehiculoForm.placa" /></label>
            <label class="campo"><span>Tipo</span><input type="text" [(ngModel)]="vehiculoForm.tipo" /></label>
            <label class="campo"><span>Marca</span><input type="text" [(ngModel)]="vehiculoForm.marca" /></label>
            <label class="campo"><span>Modelo</span><input type="text" [(ngModel)]="vehiculoForm.modelo" /></label>
            <label class="campo"><span>Año</span><input type="number" [(ngModel)]="vehiculoForm.anio" /></label>
            <label class="campo"><span>Responsable</span><input type="text" [(ngModel)]="vehiculoForm.responsable" /></label>
            <label class="campo"><span>Horómetro</span><input type="number" [(ngModel)]="vehiculoForm.horometro" /></label>
            @if (vehiculoEditId()) {
              <label class="campo">
                <span>Estado</span>
                <select [(ngModel)]="vehiculoForm.estado">
                  <option value="operativo">Operativo</option>
                  <option value="en_taller">En taller</option>
                  <option value="inactivo">Inactivo</option>
                </select>
              </label>
            }
            <label class="campo"><span>Próximo mantenimiento</span><input type="date" [(ngModel)]="vehiculoForm.proximoMantenimiento" /></label>
            <label class="campo"><span>Documento vence</span><input type="date" [(ngModel)]="vehiculoForm.documentoVence" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalVehiculo.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarVehiculo()">Guardar</button>
        </div>
      </div>
    }

    @if (modalMantenimiento()) {
      <div class="modal-fondo" (click)="modalMantenimiento.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nuevo mantenimiento</h2><p>Al abrirlo, el vehículo pasa a estado "en taller"</p></div>
          <button class="btn-cerrar" type="button" (click)="modalMantenimiento.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo">
              <span>Vehículo</span>
              <select [(ngModel)]="mantenimientoForm.vehiculoId">
                @for (v of vehiculos(); track v['id']) { <option [ngValue]="v['id']">{{ v['placa'] }} · {{ v['tipo'] }}</option> }
              </select>
            </label>
            <label class="campo">
              <span>Tipo</span>
              <select [(ngModel)]="mantenimientoForm.tipo"><option value="preventivo">Preventivo</option><option value="correctivo">Correctivo</option></select>
            </label>
            <label class="campo"><span>Costo estimado</span><input type="number" min="0" step="0.01" [(ngModel)]="mantenimientoForm.costo" /></label>
            <label class="campo ancho-total"><span>Descripción</span><textarea [(ngModel)]="mantenimientoForm.descripcion"></textarea></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalMantenimiento.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarMantenimiento()">Crear</button>
        </div>
      </div>
    }

    @if (cierre(); as m) {
      <div class="modal-fondo" (click)="cierre.set(null)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Cerrar mantenimiento #{{ m['id'] }}</h2><p>{{ m['placa'] }} · el vehículo vuelve a estar operativo</p></div>
          <button class="btn-cerrar" type="button" (click)="cierre.set(null)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <label class="campo"><span>Costo final (USD)</span><input type="number" min="0" step="0.01" [(ngModel)]="costoCierre" /></label>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="cierre.set(null)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="cerrarMantenimiento(m['id'])">Cerrar mantenimiento</button>
        </div>
      </div>
    }
  `,
})
export class TransportePage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'vehiculos' | 'mantenimientos' | 'eventos'>('vehiculos');
  readonly vehiculos = signal<Fila[]>([]);
  readonly mantenimientos = signal<Fila[]>([]);
  readonly eventos = signal<Fila[]>([]);
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalVehiculo = signal(false);
  readonly vehiculoEditId = signal<number | null>(null);
  readonly modalMantenimiento = signal(false);
  readonly cierre = signal<Fila | null>(null);
  readonly puedeOperar = computed(() => this.erp.puede('OPERACIONES'));

  vehiculoForm = { placa: '', tipo: '', marca: '', modelo: '', anio: new Date().getFullYear(), responsable: '', horometro: 0, estado: 'operativo', proximoMantenimiento: '', documentoVence: '' };
  mantenimientoForm = { vehiculoId: 0, tipo: 'preventivo', descripcion: '', costo: 0 };
  costoCierre = 0;

  ngOnInit(): void {
    this.cargarTodo();
  }

  cargarTodo(): void {
    this.erp.get<Fila[]>('/api/vehiculos').subscribe({
      next: (filas) => this.vehiculos.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
    this.cargarMantenimientos();
  }

  cargarMantenimientos(): void {
    this.erp.get<Fila[]>('/api/mantenimientos').subscribe({
      next: (filas) => this.mantenimientos.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarEventos(): void {
    this.erp.get<Fila[]>('/api/flota/eventos').subscribe({
      next: (filas) => this.eventos.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirVehiculo(v?: Fila): void {
    if (v) {
      this.vehiculoEditId.set(Number(v['id']));
      this.vehiculoForm = {
        placa: v['placa'] ?? '', tipo: v['tipo'] ?? '', marca: v['marca'] ?? '', modelo: v['modelo'] ?? '',
        anio: Number(v['anio'] ?? new Date().getFullYear()), responsable: v['responsable'] ?? '', horometro: Number(v['horometro'] ?? 0),
        estado: v['estado'] ?? 'operativo', proximoMantenimiento: v['proximoMantenimiento'] ?? '', documentoVence: v['documentoVence'] ?? '',
      };
    } else {
      this.vehiculoEditId.set(null);
      this.vehiculoForm = { placa: '', tipo: '', marca: '', modelo: '', anio: new Date().getFullYear(), responsable: '', horometro: 0, estado: 'operativo', proximoMantenimiento: '', documentoVence: '' };
    }
    this.modalVehiculo.set(true);
  }

  guardarVehiculo(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    const id = this.vehiculoEditId();
    const peticion = id ? this.erp.put<Fila>(`/api/vehiculos/${id}`, this.vehiculoForm) : this.erp.post<Fila>('/api/vehiculos', this.vehiculoForm);
    peticion.subscribe({
      next: (v) => {
        this.guardando.set(false);
        this.modalVehiculo.set(false);
        this.mostrar(`Vehículo ${v['placa']} guardado.`);
        this.cargarTodo();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  abrirMantenimiento(): void {
    this.mantenimientoForm = { vehiculoId: Number(this.vehiculos()[0]?.['id'] ?? 0), tipo: 'preventivo', descripcion: '', costo: 0 };
    this.modalMantenimiento.set(true);
  }

  guardarMantenimiento(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/mantenimientos', this.mantenimientoForm).subscribe({
      next: (m) => {
        this.guardando.set(false);
        this.modalMantenimiento.set(false);
        this.mostrar(`Mantenimiento #${m['id']} abierto para ${m['placa']}.`);
        this.cargarTodo();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  abrirCierre(m: Fila): void {
    this.costoCierre = Number(m['costo'] ?? 0);
    this.cierre.set(m);
  }

  cerrarMantenimiento(id: number): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>(`/api/mantenimientos/${id}/cerrar`, { costo: Number(this.costoCierre) }).subscribe({
      next: (m) => {
        this.guardando.set(false);
        this.cierre.set(null);
        this.mostrar(`Mantenimiento #${m['id']} cerrado; ${m['placa']} quedó operativo.`);
        this.cargarTodo();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }
}
