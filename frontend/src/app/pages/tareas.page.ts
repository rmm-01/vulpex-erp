import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-tareas',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Tareas y seguimiento</h1>
        <p>Asignaciones internas por responsable, prioridad y fecha límite</p>
      </div>
      <div class="acciones">
        <button class="btn btn-primario" type="button" (click)="abrirTarea()">+ Nueva tarea</button>
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    <div class="kpi-grid">
      <div class="kpi"><span>Pendientes</span><strong>{{ conteo('pendiente') }}</strong><small>Sin iniciar</small></div>
      <div class="kpi"><span>En progreso</span><strong>{{ conteo('en_progreso') }}</strong><small>En ejecución</small></div>
      <div class="kpi"><span>Completadas</span><strong>{{ conteo('completada') }}</strong><small>Cerradas</small></div>
      <div class="kpi alerta"><span>Prioridad alta</span><strong>{{ altaPendiente() }}</strong><small>Abiertas de prioridad alta</small></div>
    </div>

    <div class="tabla-card">
      <div class="tabla-card-cabecera"><h2>Tablero de tareas</h2></div>
      <div class="tabla-envoltorio">
        <table class="tabla">
          <thead><tr><th>Título</th><th>Descripción</th><th>Responsable</th><th>Prioridad</th><th>Estado</th><th>Límite</th><th>Acciones</th></tr></thead>
          <tbody>
            @for (t of tareas(); track t['id']) {
              <tr>
                <td class="principal">{{ t['titulo'] }}</td>
                <td>{{ t['descripcion'] || '—' }}</td>
                <td>{{ t['responsable'] || 'Sin asignar' }}</td>
                <td><span class="badge {{ badge(t['prioridad'] === 'alta' ? 'rojo' : t['prioridad'] === 'media' ? 'ambar' : 'gris') }}">{{ estado(t['prioridad']) }}</span></td>
                <td><span class="badge {{ badge(t['estado']) }}">{{ estado(t['estado']) }}</span></td>
                <td>{{ fecha(t['fechaLimite']) }}</td>
                <td>
                  <div class="acciones-celda">
                    @if (t['estado'] !== 'completada') {
                      <button class="btn btn-sm btn-exito" type="button" (click)="cambiarEstado(t['id'], 'completada')">Completar</button>
                    }
                    @if (t['estado'] === 'pendiente') {
                      <button class="btn btn-sm" type="button" (click)="cambiarEstado(t['id'], 'en_progreso')">Iniciar</button>
                    }
                    <button class="btn btn-sm" type="button" (click)="abrirTarea(t)">Editar</button>
                  </div>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="vacio">No hay tareas registradas.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    @if (modalTarea()) {
      <div class="modal-fondo" (click)="modalTarea.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ tareaEditId() ? 'Editar tarea' : 'Nueva tarea' }}</h2><p>Seguimiento operativo</p></div>
          <button class="btn-cerrar" type="button" (click)="modalTarea.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo ancho-total"><span>Título</span><input type="text" [(ngModel)]="tareaForm.titulo" /></label>
            <label class="campo ancho-total"><span>Descripción</span><textarea [(ngModel)]="tareaForm.descripcion"></textarea></label>
            <label class="campo">
              <span>Responsable</span>
              <select [(ngModel)]="tareaForm.responsableId">
                <option [ngValue]="null">Sin asignar</option>
                @for (u of responsables(); track u['id']) { <option [ngValue]="u['id']">{{ u['nombre'] }} · {{ u['rol'] }}</option> }
              </select>
            </label>
            <label class="campo">
              <span>Prioridad</span>
              <select [(ngModel)]="tareaForm.prioridad"><option value="alta">Alta</option><option value="media">Media</option><option value="baja">Baja</option></select>
            </label>
            <label class="campo">
              <span>Estado</span>
              <select [(ngModel)]="tareaForm.estado"><option value="pendiente">Pendiente</option><option value="en_progreso">En progreso</option><option value="completada">Completada</option></select>
            </label>
            <label class="campo"><span>Fecha límite</span><input type="date" [(ngModel)]="tareaForm.fechaLimite" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalTarea.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarTarea()">Guardar</button>
        </div>
      </div>
    }
  `,
})
export class TareasPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tareas = signal<Fila[]>([]);
  readonly responsables = signal<Fila[]>([]);
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalTarea = signal(false);
  readonly tareaEditId = signal<number | null>(null);

  readonly conteo = (estado: string) => this.tareas().filter((t) => t['estado'] === estado).length;
  readonly altaPendiente = computed(() => this.tareas().filter((t) => t['prioridad'] === 'alta' && t['estado'] !== 'completada').length);

  tareaForm = { titulo: '', descripcion: '', responsableId: null as number | null, prioridad: 'media', estado: 'pendiente', fechaLimite: '' };

  ngOnInit(): void {
    this.cargar();
    this.erp.get<Fila[]>('/api/usuarios/resumen').subscribe({
      next: (filas) => this.responsables.set(filas),
      error: () => this.responsables.set([]),
    });
  }

  cargar(): void {
    this.erp.get<Fila[]>('/api/tareas').subscribe({
      next: (filas) => this.tareas.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirTarea(t?: Fila): void {
    if (t) {
      this.tareaEditId.set(Number(t['id']));
      this.tareaForm = {
        titulo: t['titulo'] ?? '', descripcion: t['descripcion'] ?? '', responsableId: t['responsableId'] ? Number(t['responsableId']) : null,
        prioridad: t['prioridad'] ?? 'media', estado: t['estado'] ?? 'pendiente', fechaLimite: t['fechaLimite'] ?? '',
      };
    } else {
      this.tareaEditId.set(null);
      this.tareaForm = { titulo: '', descripcion: '', responsableId: null, prioridad: 'media', estado: 'pendiente', fechaLimite: '' };
    }
    this.modalTarea.set(true);
  }

  guardarTarea(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    const id = this.tareaEditId();
    const peticion = id ? this.erp.put<Fila>(`/api/tareas/${id}`, this.tareaForm) : this.erp.post<Fila>('/api/tareas', this.tareaForm);
    peticion.subscribe({
      next: (t) => {
        this.guardando.set(false);
        this.modalTarea.set(false);
        this.mostrar(`Tarea "${t['titulo']}" guardada.`);
        this.cargar();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  cambiarEstado(id: number, estado: string): void {
    this.erp.put<Fila>(`/api/tareas/${id}`, { estado }).subscribe({
      next: (t) => {
        this.mostrar(`Tarea "${t['titulo']}" → ${this.estado(estado)}.`);
        this.cargar();
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }
}
