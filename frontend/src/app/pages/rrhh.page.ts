import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-rrhh',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>RRHH y asistencia</h1>
        <p>Planilla base de empleados y control diario de asistencia</p>
      </div>
      <div class="acciones">
        @if (tab() === 'empleados' && puedeRrhh()) { <button class="btn btn-primario" type="button" (click)="abrirEmpleado()">+ Nuevo empleado</button> }
        @if (tab() === 'asistencia' && puedeRrhh()) { <button class="btn btn-primario" type="button" (click)="abrirAsistencia()">+ Registrar asistencia</button> }
        @if (tab() === 'novedades' && puedeRrhh()) { <button class="btn btn-primario" type="button" (click)="abrirNovedad()">+ Nueva novedad</button> }
      </div>
    </header>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'empleados'" type="button" (click)="tab.set('empleados')">Empleados</button>
      <button class="tab" [class.activo]="tab() === 'asistencia'" type="button" (click)="tab.set('asistencia'); cargarAsistencias()">Asistencia</button>
      <button class="tab" [class.activo]="tab() === 'novedades'" type="button" (click)="tab.set('novedades'); cargarNovedades()">Novedades</button>
      <button class="tab" [class.activo]="tab() === 'planilla'" type="button" (click)="tab.set('planilla'); cargarPlanilla()">Planilla</button>
    </div>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    @if (tab() === 'empleados') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Empleados</h2><button class="btn btn-sm" type="button" (click)="cargarEmpleados()">Actualizar</button></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Documento</th><th>Nombre</th><th>Cargo</th><th>Área</th><th>Ingreso</th><th class="num">Sueldo</th><th>Estado</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (e of empleados(); track e['id']) {
                <tr>
                  <td class="mono">{{ e['documento'] }}</td>
                  <td class="principal">{{ e['nombre'] }}</td>
                  <td>{{ e['cargo'] }}</td>
                  <td>{{ e['area'] }}</td>
                  <td>{{ fecha(e['fechaIngreso']) }}</td>
                  <td class="num">{{ money(e['sueldo']) }}</td>
                  <td><span class="badge {{ badge(e['activo'] ? 'activo' : 'inactivo') }}">{{ e['activo'] ? 'Activo' : 'Inactivo' }}</span></td>
                  <td>
                    @if (puedeRrhh()) { <button class="btn btn-sm" type="button" (click)="abrirEmpleado(e)">Editar</button> }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else if (tab() === 'asistencia') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Asistencia diaria</h2>
          <div class="filtros">
            <input type="date" [ngModel]="filtroFecha()" (ngModelChange)="filtroFecha.set($event); cargarAsistencias()" />
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Fecha</th><th>Empleado</th><th>Área</th><th>Estado</th><th class="num">Horas</th><th>Observación</th></tr></thead>
            <tbody>
              @for (a of asistencias(); track a['id']) {
                <tr>
                  <td>{{ fecha(a['fecha']) }}</td>
                  <td class="principal">{{ a['empleado'] }}</td>
                  <td>{{ a['area'] }}</td>
                  <td><span class="badge {{ badge(a['estado']) }}">{{ estado(a['estado']) }}</span></td>
                  <td class="num">{{ num(a['horas'], 1) }}</td>
                  <td>{{ a['observacion'] || '—' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="vacio">Sin registros de asistencia para esa fecha.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else if (tab() === 'novedades') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Novedades de personal</h2><button class="btn btn-sm" type="button" (click)="cargarNovedades()">Actualizar</button></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Fecha</th><th>Empleado</th><th>Área</th><th>Tipo</th><th class="num">Horas</th><th class="num">Monto</th><th>Detalle</th><th>Usuario</th></tr></thead>
            <tbody>
              @for (n of novedades(); track n['id']) {
                <tr>
                  <td>{{ fecha(n['fecha']) }}</td>
                  <td class="principal">{{ n['empleado'] }}</td>
                  <td>{{ n['area'] }}</td>
                  <td><span class="badge {{ badge(n['tipo'] === 'adelanto' ? 'pendiente' : n['tipo'] === 'hora_extra' ? 'activo' : 'azul') }}">{{ estado(n['tipo']) }}</span></td>
                  <td class="num">{{ n['horas'] ? num(n['horas'], 1) : '—' }}</td>
                  <td class="num">{{ money(n['monto']) }}</td>
                  <td>{{ n['detalle'] || '—' }}</td>
                  <td>{{ n['usuario'] || '—' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="vacio">Sin novedades registradas.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    } @else {
      <div class="kpi-grid">
        <div class="kpi destacado"><span>Periodo</span><strong>{{ periodoPlanilla() }}</strong><small>Planilla base mensual</small></div>
        <div class="kpi"><span>Empleados activos</span><strong>{{ (planilla()?.['empleados'] || []).length }}</strong><small>Incluye sueldo, extras y adelantos</small></div>
        <div class="kpi"><span>Total neto</span><strong>{{ money(planilla()?.['totalNeto'] ?? 0) }}</strong><small>Neto del periodo</small></div>
      </div>
      <div class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Planilla base</h2>
          <div class="filtros">
            <input type="month" [ngModel]="periodoPlanilla()" (ngModelChange)="periodoPlanilla.set($event); cargarPlanilla()" />
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Empleado</th><th>Área</th><th class="num">Sueldo base</th><th class="num">Extras</th><th class="num">Adelantos</th><th class="num">Neto</th></tr></thead>
            <tbody>
              @for (e of (planilla()?.['empleados'] || []); track e['empleadoId']) {
                <tr>
                  <td class="principal">{{ e['empleado'] }}</td>
                  <td>{{ e['area'] }}</td>
                  <td class="num">{{ money(e['sueldo']) }}</td>
                  <td class="num">{{ money(e['extras']) }}</td>
                  <td class="num">{{ money(e['adelantos']) }}</td>
                  <td class="num principal">{{ money(e['neto']) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalNovedad()) {
      <div class="modal-fondo" (click)="modalNovedad.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nueva novedad de RRHH</h2><p>Horas extras, vacaciones, adelantos, contratos o exámenes</p></div>
          <button class="btn-cerrar" type="button" (click)="modalNovedad.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Empleado</span>
              <select [(ngModel)]="novedadForm.empleadoId">
                @for (e of empleados(); track e['id']) { <option [ngValue]="e['id']">{{ e['nombre'] }} · {{ e['area'] }}</option> }
              </select>
            </label>
            <label class="campo"><span>Tipo</span>
              <select [(ngModel)]="novedadForm.tipo">
                <option value="hora_extra">Hora extra</option><option value="vacacion">Vacaciones</option><option value="adelanto">Adelanto</option><option value="contrato">Contrato</option><option value="examen_medico">Examen médico</option>
              </select>
            </label>
            <label class="campo"><span>Fecha</span><input type="date" [(ngModel)]="novedadForm.fecha" /></label>
            <label class="campo"><span>Horas</span><input type="number" min="0" step="0.5" [(ngModel)]="novedadForm.horas" /></label>
            <label class="campo"><span>Monto</span><input type="number" min="0" step="0.01" [(ngModel)]="novedadForm.monto" /></label>
            <label class="campo ancho-total"><span>Detalle</span><input type="text" [(ngModel)]="novedadForm.detalle" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalNovedad.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarNovedad()">Registrar</button>
        </div>
      </div>
    }

    @if (modalEmpleado()) {
      <div class="modal-fondo" (click)="modalEmpleado.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ empleadoEditId() ? 'Editar empleado' : 'Nuevo empleado' }}</h2><p>Datos de planilla base</p></div>
          <button class="btn-cerrar" type="button" (click)="modalEmpleado.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Documento</span><input type="text" [(ngModel)]="empleadoForm.documento" /></label>
            <label class="campo"><span>Nombre</span><input type="text" [(ngModel)]="empleadoForm.nombre" /></label>
            <label class="campo"><span>Cargo</span><input type="text" [(ngModel)]="empleadoForm.cargo" /></label>
            <label class="campo"><span>Área</span><input type="text" [(ngModel)]="empleadoForm.area" /></label>
            <label class="campo"><span>Fecha de ingreso</span><input type="date" [(ngModel)]="empleadoForm.fechaIngreso" /></label>
            <label class="campo"><span>Sueldo</span><input type="number" min="0" step="0.01" [(ngModel)]="empleadoForm.sueldo" /></label>
            @if (empleadoEditId()) {
              <label class="inline-check"><input type="checkbox" [(ngModel)]="empleadoForm.activo" /> Empleado activo</label>
            }
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalEmpleado.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarEmpleado()">Guardar</button>
        </div>
      </div>
    }

    @if (modalAsistencia()) {
      <div class="modal-fondo" (click)="modalAsistencia.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Registrar asistencia</h2><p>Si ya existe un registro para ese día, se actualiza</p></div>
          <button class="btn-cerrar" type="button" (click)="modalAsistencia.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo">
              <span>Empleado</span>
              <select [(ngModel)]="asistenciaForm.empleadoId">
                @for (e of empleados(); track e['id']) { <option [ngValue]="e['id']">{{ e['nombre'] }} · {{ e['area'] }}</option> }
              </select>
            </label>
            <label class="campo"><span>Fecha</span><input type="date" [(ngModel)]="asistenciaForm.fecha" /></label>
            <label class="campo">
              <span>Estado</span>
              <select [(ngModel)]="asistenciaForm.estado">
                <option value="presente">Presente</option>
                <option value="falta">Falta</option>
                <option value="vacaciones">Vacaciones</option>
                <option value="permiso">Permiso</option>
              </select>
            </label>
            <label class="campo"><span>Horas</span><input type="number" min="0" max="24" step="0.5" [(ngModel)]="asistenciaForm.horas" /></label>
            <label class="campo ancho-total"><span>Observación</span><input type="text" [(ngModel)]="asistenciaForm.observacion" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalAsistencia.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarAsistencia()">Registrar</button>
        </div>
      </div>
    }
  `,
})
export class RrhhPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'empleados' | 'asistencia' | 'novedades' | 'planilla'>('empleados');
  readonly empleados = signal<Fila[]>([]);
  readonly asistencias = signal<Fila[]>([]);
  readonly novedades = signal<Fila[]>([]);
  readonly planilla = signal<Fila | null>(null);
  readonly periodoPlanilla = signal(new Date().toISOString().slice(0, 7));
  readonly modalNovedad = signal(false);
  readonly filtroFecha = signal(new Date().toISOString().slice(0, 10));
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalEmpleado = signal(false);
  readonly empleadoEditId = signal<number | null>(null);
  readonly modalAsistencia = signal(false);
  readonly puedeRrhh = computed(() => this.erp.puede('RRHH'));

  empleadoForm = { documento: '', nombre: '', cargo: '', area: '', fechaIngreso: new Date().toISOString().slice(0, 10), sueldo: 0, activo: true };
  asistenciaForm = { empleadoId: 0, fecha: new Date().toISOString().slice(0, 10), estado: 'presente', horas: 8, observacion: '' };
  novedadForm = { empleadoId: 0, tipo: 'hora_extra', fecha: new Date().toISOString().slice(0, 10), horas: 0, monto: 0, detalle: '' };

  ngOnInit(): void {
    this.cargarEmpleados();
  }

  cargarEmpleados(): void {
    this.erp.get<Fila[]>('/api/empleados').subscribe({
      next: (filas) => this.empleados.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarAsistencias(): void {
    this.erp.get<Fila[]>('/api/asistencias', { fecha: this.filtroFecha() || null }).subscribe({
      next: (filas) => this.asistencias.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarNovedades(): void {
    this.erp.get<Fila[]>('/api/rrhh/novedades').subscribe({
      next: (filas) => this.novedades.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  cargarPlanilla(): void {
    this.erp.get<Fila>('/api/rrhh/planilla', { periodo: this.periodoPlanilla() }).subscribe({
      next: (datos) => this.planilla.set(datos),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  abrirNovedad(): void {
    this.novedadForm = { empleadoId: Number(this.empleados()[0]?.['id'] ?? 0), tipo: 'hora_extra', fecha: new Date().toISOString().slice(0, 10), horas: 0, monto: 0, detalle: '' };
    this.modalNovedad.set(true);
  }

  guardarNovedad(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/rrhh/novedades', { ...this.novedadForm, empleadoId: Number(this.novedadForm.empleadoId), horas: Number(this.novedadForm.horas), monto: Number(this.novedadForm.monto) }).subscribe({
      next: (n) => {
        this.guardando.set(false);
        this.modalNovedad.set(false);
        this.mostrar(`Novedad de ${n['empleado']} registrada.`);
        this.cargarNovedades();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirEmpleado(e?: Fila): void {
    if (e) {
      this.empleadoEditId.set(Number(e['id']));
      this.empleadoForm = {
        documento: e['documento'] ?? '', nombre: e['nombre'] ?? '', cargo: e['cargo'] ?? '', area: e['area'] ?? '',
        fechaIngreso: e['fechaIngreso'] ?? '', sueldo: Number(e['sueldo'] ?? 0), activo: Number(e['activo']) === 1,
      };
    } else {
      this.empleadoEditId.set(null);
      this.empleadoForm = { documento: '', nombre: '', cargo: '', area: '', fechaIngreso: new Date().toISOString().slice(0, 10), sueldo: 0, activo: true };
    }
    this.modalEmpleado.set(true);
  }

  guardarEmpleado(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    const id = this.empleadoEditId();
    const peticion = id ? this.erp.put<Fila>(`/api/empleados/${id}`, this.empleadoForm) : this.erp.post<Fila>('/api/empleados', this.empleadoForm);
    peticion.subscribe({
      next: (e) => {
        this.guardando.set(false);
        this.modalEmpleado.set(false);
        this.mostrar(`Empleado ${e['nombre']} guardado.`);
        this.cargarEmpleados();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  abrirAsistencia(): void {
    this.asistenciaForm = {
      empleadoId: Number(this.empleados()[0]?.['id'] ?? 0), fecha: this.filtroFecha(), estado: 'presente', horas: 8, observacion: '',
    };
    this.modalAsistencia.set(true);
  }

  guardarAsistencia(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/asistencias', {
      empleadoId: Number(this.asistenciaForm.empleadoId), fecha: this.asistenciaForm.fecha, estado: this.asistenciaForm.estado,
      horas: Number(this.asistenciaForm.horas), observacion: this.asistenciaForm.observacion,
    }).subscribe({
      next: (a) => {
        this.guardando.set(false);
        this.modalAsistencia.set(false);
        this.mostrar(`Asistencia de ${a['empleado']} registrada como ${this.estado(a['estado'])}.`);
        this.cargarAsistencias();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }
}
