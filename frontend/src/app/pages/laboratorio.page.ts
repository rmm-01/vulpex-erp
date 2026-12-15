import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-laboratorio',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Laboratorio y geología</h1>
        <p>Muestras de campo y resultados de análisis</p>
      </div>
      <div class="acciones">
        @if (puedeOperar()) { <button class="btn btn-primario" type="button" (click)="abrirMuestra()">+ Nueva muestra</button> }
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    <div class="tabla-card">
      <div class="tabla-card-cabecera"><h2>Muestras registradas</h2></div>
      <div class="tabla-envoltorio">
        <table class="tabla">
          <thead><tr><th>Código</th><th>Proyecto</th><th>Tipo</th><th>Fecha</th><th>Responsable</th><th>Estado</th><th class="num">Análisis</th><th>Acciones</th></tr></thead>
          <tbody>
            @for (m of muestras(); track m['id']) {
              <tr>
                <td class="mono principal">{{ m['codigo'] }}</td>
                <td>{{ m['proyecto'] }}</td>
                <td>{{ m['tipo'] }}</td>
                <td>{{ fecha(m['fecha']) }}</td>
                <td>{{ m['responsable'] }}</td>
                <td><span class="badge {{ badge(m['estado']) }}">{{ estado(m['estado']) }}</span></td>
                <td class="num">{{ m['cantidadAnalisis'] }}</td>
                <td><button class="btn btn-sm" type="button" (click)="verMuestra(m['id'])">Abrir</button></td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="vacio">Sin muestras registradas.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    @if (modalMuestra()) {
      <div class="modal-fondo" (click)="modalMuestra.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nueva muestra</h2><p>El código se genera automáticamente</p></div>
          <button class="btn-cerrar" type="button" (click)="modalMuestra.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Proyecto / Sector</span><input type="text" [(ngModel)]="muestraForm.proyecto" /></label>
            <label class="campo"><span>Tipo</span><select [(ngModel)]="muestraForm.tipo"><option value="Roca">Roca</option><option value="Suelo">Suelo</option><option value="Relave">Relave</option><option value="Concentrado">Concentrado</option></select></label>
            <label class="campo ancho-total"><span>Responsable</span><input type="text" [(ngModel)]="muestraForm.responsable" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalMuestra.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarMuestra()">Registrar</button>
        </div>
      </div>
    }

    @if (detalle(); as m) {
      <div class="modal-fondo" (click)="detalle.set(null)"></div>
      <div class="modal modal-ancho">
        <div class="modal-cabecera">
          <div><h2>{{ m['codigo'] }} · {{ m['proyecto'] }}</h2><p>{{ m['tipo'] }} · registrada el {{ fecha(m['fecha']) }} por {{ m['responsable'] }}</p></div>
          <button class="btn-cerrar" type="button" (click)="detalle.set(null)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="detalle-grid">
            <div class="detalle-item"><span>Estado</span><strong><span class="badge {{ badge(m['estado']) }}">{{ estado(m['estado']) }}</span></strong></div>
            <div class="detalle-item"><span>Análisis</span><strong>{{ m['analisis']?.length ?? 0 }}</strong></div>
          </div>
          <div class="tabla-card">
            <div class="tabla-envoltorio">
              <table class="tabla">
                <thead><tr><th>Elemento</th><th class="num">Ley</th><th>Unidad</th><th>Fecha</th></tr></thead>
                <tbody>
                  @for (a of m['analisis'] ?? []; track a['id']) {
                    <tr><td class="principal">{{ a['elemento'] }}</td><td class="num">{{ num(a['ley'], 2) }}</td><td>{{ a['unidad'] }}</td><td>{{ fecha(a['fecha']) }}</td></tr>
                  } @empty {
                    <tr><td colspan="4" class="vacio">Sin análisis registrados todavía.</td></tr>
                  }
                </tbody>
              </table>
            </div>
          </div>
          @if (puedeOperar()) {
            <div>
              <p class="subtitulo">Agregar resultado de análisis</p>
              <div class="form-grid">
                <label class="campo"><span>Elemento</span><input type="text" [(ngModel)]="analisisForm.elemento" placeholder="Au, Ag, Cu…" /></label>
                <label class="campo"><span>Ley</span><input type="number" min="0" step="0.01" [(ngModel)]="analisisForm.ley" /></label>
                <label class="campo"><span>Unidad</span><input type="text" [(ngModel)]="analisisForm.unidad" placeholder="g/t, %" /></label>
                <div class="campo" style="justify-content: flex-end"><button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="agregarAnalisis(m['id'])">Agregar análisis</button></div>
              </div>
            </div>
          }
        </div>
        <div class="modal-pie"><button class="btn" type="button" (click)="detalle.set(null)">Cerrar</button></div>
      </div>
    }
  `,
})
export class LaboratorioPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly muestras = signal<Fila[]>([]);
  readonly detalle = signal<Fila | null>(null);
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalMuestra = signal(false);
  readonly puedeOperar = computed(() => this.erp.puede('OPERACIONES'));

  muestraForm = { proyecto: '', tipo: 'Roca', responsable: '' };
  analisisForm = { elemento: '', ley: 0, unidad: 'g/t' };

  ngOnInit(): void {
    this.cargar();
  }

  cargar(): void {
    this.erp.get<Fila[]>('/api/muestras').subscribe({
      next: (filas) => this.muestras.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirMuestra(): void {
    this.muestraForm = { proyecto: '', tipo: 'Roca', responsable: '' };
    this.modalMuestra.set(true);
  }

  guardarMuestra(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/muestras', this.muestraForm).subscribe({
      next: (m) => {
        this.guardando.set(false);
        this.modalMuestra.set(false);
        this.mostrar(`Muestra ${m['codigo']} registrada.`);
        this.cargar();
        this.detalle.set(m);
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  verMuestra(id: number): void {
    this.erp.get<Fila>(`/api/muestras/${id}`).subscribe({
      next: (m) => { this.detalle.set(m); this.analisisForm = { elemento: '', ley: 0, unidad: 'g/t' }; },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  agregarAnalisis(muestraId: number): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>(`/api/muestras/${muestraId}/analisis`, {
      elemento: this.analisisForm.elemento, ley: Number(this.analisisForm.ley), unidad: this.analisisForm.unidad,
    }).subscribe({
      next: (m) => {
        this.guardando.set(false);
        this.detalle.set(m);
        this.analisisForm = { elemento: '', ley: 0, unidad: 'g/t' };
        this.mostrar(`Análisis agregado a ${m['codigo']}.`);
        this.cargar();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }
}
