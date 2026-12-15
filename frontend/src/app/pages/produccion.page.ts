import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-produccion',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Producción</h1>
        <p>Partes diarios por turno y planta · toneladas procesadas y ley promedio</p>
      </div>
      <div class="acciones">
        @if (puedeOperar()) { <button class="btn btn-primario" type="button" (click)="abrirParte()">+ Nuevo parte</button> }
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    <div class="kpi-grid">
      <div class="kpi destacado"><span>Partes registrados</span><strong>{{ partes().length }}</strong><small>Historial visible</small></div>
      <div class="kpi"><span>Toneladas acumuladas</span><strong>{{ num(totalToneladas()) }} t</strong><small>Suma de partes visibles</small></div>
      <div class="kpi"><span>Ley promedio</span><strong>{{ num(leyPromedio(), 2) }}</strong><small>Promedio ponderado simple</small></div>
      <div class="kpi"><span>Áreas activas</span><strong>{{ areas().length }}</strong><small>{{ areas().join(', ') }}</small></div>
    </div>

    <div class="tabla-card">
      <div class="tabla-card-cabecera"><h2>Partes de producción</h2></div>
      <div class="tabla-envoltorio">
        <table class="tabla">
          <thead><tr><th>Fecha</th><th>Turno</th><th>Área</th><th class="num">Toneladas</th><th class="num">Ley</th><th>Responsable</th><th>Observación</th><th>Registró</th></tr></thead>
          <tbody>
            @for (p of partes(); track p['id']) {
              <tr>
                <td>{{ fecha(p['fecha']) }}</td>
                <td>{{ p['turno'] }}</td>
                <td class="principal">{{ p['area'] }}</td>
                <td class="num">{{ num(p['toneladas'], 1) }}</td>
                <td class="num">{{ num(p['ley'], 2) }}</td>
                <td>{{ p['responsable'] }}</td>
                <td>{{ p['observacion'] || '—' }}</td>
                <td>{{ p['creadoPor'] || '—' }}</td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="vacio">Sin partes de producción.</td></tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    @if (modalParte()) {
      <div class="modal-fondo" (click)="modalParte.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nuevo parte de producción</h2><p>Registro diario por planta o área</p></div>
          <button class="btn-cerrar" type="button" (click)="modalParte.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Fecha</span><input type="date" [(ngModel)]="parteForm.fecha" /></label>
            <label class="campo"><span>Turno</span><select [(ngModel)]="parteForm.turno"><option value="Día">Día</option><option value="Noche">Noche</option></select></label>
            <label class="campo"><span>Área / Planta</span><input type="text" [(ngModel)]="parteForm.area" placeholder="Planta 1" /></label>
            <label class="campo"><span>Toneladas</span><input type="number" min="0.01" step="0.01" [(ngModel)]="parteForm.toneladas" /></label>
            <label class="campo"><span>Ley</span><input type="number" min="0" step="0.01" [(ngModel)]="parteForm.ley" /></label>
            <label class="campo"><span>Responsable</span><input type="text" [(ngModel)]="parteForm.responsable" /></label>
            <label class="campo ancho-total"><span>Observación</span><textarea [(ngModel)]="parteForm.observacion"></textarea></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalParte.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarParte()">Guardar</button>
        </div>
      </div>
    }
  `,
})
export class ProduccionPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly partes = signal<Fila[]>([]);
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalParte = signal(false);
  readonly puedeOperar = computed(() => this.erp.puede('OPERACIONES'));

  readonly totalToneladas = computed(() => this.partes().reduce((s, p) => s + Number(p['toneladas'] || 0), 0));
  readonly leyPromedio = computed(() => this.partes().length ? this.partes().reduce((s, p) => s + Number(p['ley'] || 0), 0) / this.partes().length : 0);
  readonly areas = computed(() => [...new Set(this.partes().map((p) => String(p['area'] ?? '')))]);

  parteForm = { fecha: new Date().toISOString().slice(0, 10), turno: 'Día', area: 'Planta 1', toneladas: 200, ley: 2, responsable: '', observacion: '' };

  ngOnInit(): void {
    this.cargar();
  }

  cargar(): void {
    this.erp.get<Fila[]>('/api/partes-produccion').subscribe({
      next: (filas) => this.partes.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirParte(): void {
    this.parteForm = { fecha: new Date().toISOString().slice(0, 10), turno: 'Día', area: 'Planta 1', toneladas: 200, ley: 2, responsable: '', observacion: '' };
    this.modalParte.set(true);
  }

  guardarParte(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post<Fila>('/api/partes-produccion', {
      ...this.parteForm, toneladas: Number(this.parteForm.toneladas), ley: Number(this.parteForm.ley),
    }).subscribe({
      next: (p) => {
        this.guardando.set(false);
        this.modalParte.set(false);
        this.mostrar(`Parte de ${p['area']} registrado.`);
        this.cargar();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }
}
