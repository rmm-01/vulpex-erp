import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-admin',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Administración del sistema</h1>
        <p>Usuarios, roles, parámetros y auditoría de operaciones</p>
      </div>
      <div class="acciones">
        @if (tab() === 'usuarios') { <button class="btn btn-primario" type="button" (click)="abrirUsuario()">+ Nuevo usuario</button> }
        <button class="btn" type="button" (click)="cargar()">Actualizar</button>
      </div>
    </header>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'usuarios'" type="button" (click)="tab.set('usuarios')">Usuarios</button>
      <button class="tab" [class.activo]="tab() === 'parametros'" type="button" (click)="tab.set('parametros')">Parámetros</button>
      <button class="tab" [class.activo]="tab() === 'auditoria'" type="button" (click)="tab.set('auditoria'); cargarAuditoria()">Auditoría</button>
    </div>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    @if (tab() === 'usuarios') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Usuarios del sistema</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>ID</th><th>Usuario</th><th>Nombre</th><th>Rol</th><th>Estado</th><th>Creado</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (u of usuarios(); track u['id']) {
                <tr>
                  <td class="mono">#{{ u['id'] }}</td>
                  <td class="mono principal">{{ u['usuario'] }}</td>
                  <td>{{ u['nombre'] }}</td>
                  <td><span class="badge azul">{{ u['rol'] }}</span></td>
                  <td><span class="badge {{ badge(u['activo'] ? 'activo' : 'inactivo') }}">{{ u['activo'] ? 'Activo' : 'Inactivo' }}</span></td>
                  <td>{{ fecha(u['creadoEn']) }}</td>
                  <td><button class="btn btn-sm" type="button" (click)="abrirUsuario(u)">Editar</button></td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'parametros') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Parámetros generales</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Clave</th><th>Valor</th><th>Descripción</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (p of parametros(); track p['clave']) {
                <tr>
                  <td class="mono principal">{{ p['clave'] }}</td>
                  <td>{{ p['valor'] }}</td>
                  <td>{{ p['descripcion'] }}</td>
                  <td><button class="btn btn-sm" type="button" (click)="abrirParametro(p)">Editar</button></td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'auditoria') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera">
          <h2>Registro de auditoría</h2>
          <div class="filtros">
            <select [ngModel]="filtroEntidad()" (ngModelChange)="filtroEntidad.set($event); cargarAuditoria()">
              <option value="">Todas las entidades</option>
              <option value="auth">auth</option>
              <option value="pedidos_venta">pedidos_venta</option>
              <option value="ordenes_compra">ordenes_compra</option>
              <option value="stock">stock</option>
              <option value="comprobantes">comprobantes</option>
              <option value="usuarios">usuarios</option>
              <option value="tareas">tareas</option>
            </select>
          </div>
        </div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Fecha</th><th>Usuario</th><th>Acción</th><th>Entidad</th><th>ID</th><th>Detalle</th></tr></thead>
            <tbody>
              @for (a of auditoria(); track a['id']) {
                <tr>
                  <td class="mono">{{ fechaHora(a['fecha']) }}</td>
                  <td>{{ a['usuario'] || 'sistema' }}</td>
                  <td><span class="badge {{ badge(a['accion'] === 'ANULAR' ? 'anulado' : 'activo') }}">{{ a['accion'] }}</span></td>
                  <td class="mono">{{ a['entidad'] }}</td>
                  <td class="mono">{{ a['entidadId'] }}</td>
                  <td>{{ a['detalle'] }}</td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="vacio">Sin eventos para el filtro.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalUsuario()) {
      <div class="modal-fondo" (click)="modalUsuario.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ usuarioEditId() ? 'Editar usuario' : 'Nuevo usuario' }}</h2><p>Acceso al ERP y rol asignado</p></div>
          <button class="btn-cerrar" type="button" (click)="modalUsuario.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Usuario</span><input type="text" [(ngModel)]="usuarioForm.usuario" [disabled]="!!usuarioEditId()" /></label>
            <label class="campo"><span>Nombre completo</span><input type="text" [(ngModel)]="usuarioForm.nombre" /></label>
            <label class="campo">
              <span>Rol</span>
              <select [(ngModel)]="usuarioForm.rol">
                <option value="ADMINISTRADOR">Administrador</option>
                <option value="VENTAS">Ventas</option>
                <option value="ALMACEN">Almacén</option>
                <option value="LOGISTICA">Logística</option>
                <option value="GERENCIA">Gerencia</option>
                <option value="RRHH">RRHH</option>
                <option value="OPERACIONES">Operaciones</option>
              </select>
            </label>
            <label class="campo"><span>Contraseña {{ usuarioEditId() ? '(dejar vacío para mantener)' : '' }}</span><input type="password" [(ngModel)]="usuarioForm.password" /></label>
            @if (usuarioEditId()) {
              <label class="inline-check"><input type="checkbox" [(ngModel)]="usuarioForm.activo" /> Usuario activo</label>
            }
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalUsuario.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarUsuario()">Guardar</button>
        </div>
      </div>
    }

    @if (parametroEdit(); as parametro) {
      <div class="modal-fondo" (click)="parametroEdit.set(null)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Editar parámetro</h2><p>{{ parametro['clave'] }} · {{ parametro['descripcion'] }}</p></div>
          <button class="btn-cerrar" type="button" (click)="parametroEdit.set(null)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <label class="campo"><span>Valor</span><input type="text" [(ngModel)]="parametroValor" /></label>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="parametroEdit.set(null)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarParametro(parametro['clave'])">Guardar</button>
        </div>
      </div>
    }
  `,
})
export class AdminPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'usuarios' | 'parametros' | 'auditoria'>('usuarios');
  readonly usuarios = signal<Fila[]>([]);
  readonly parametros = signal<Fila[]>([]);
  readonly auditoria = signal<Fila[]>([]);
  readonly filtroEntidad = signal('');
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalUsuario = signal(false);
  readonly usuarioEditId = signal<number | null>(null);
  readonly parametroEdit = signal<Fila | null>(null);
  parametroValor = '';
  usuarioForm = { usuario: '', nombre: '', rol: 'VENTAS', password: '', activo: true };

  ngOnInit(): void {
    this.cargar();
  }

  cargar(): void {
    forkJoin({
      usuarios: this.erp.get<Fila[]>('/api/usuarios'),
      parametros: this.erp.get<Fila[]>('/api/parametros'),
    }).subscribe({
      next: ({ usuarios, parametros }) => {
        this.usuarios.set(usuarios);
        this.parametros.set(parametros);
      },
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
    this.cargarAuditoria();
  }

  cargarAuditoria(): void {
    this.erp.get<Fila[]>('/api/auditoria', { limite: 150, entidad: this.filtroEntidad() || null }).subscribe({
      next: (filas) => this.auditoria.set(filas),
      error: (error) => this.mostrar(this.erp.mensajeError(error), true),
    });
  }

  mostrar(mensaje: string, error = false): void {
    this.aviso.set(mensaje);
    this.esError.set(error);
  }

  abrirUsuario(u?: Fila): void {
    if (u) {
      this.usuarioEditId.set(Number(u['id']));
      this.usuarioForm = { usuario: u['usuario'] ?? '', nombre: u['nombre'] ?? '', rol: u['rol'] ?? 'VENTAS', password: '', activo: Number(u['activo']) === 1 };
    } else {
      this.usuarioEditId.set(null);
      this.usuarioForm = { usuario: '', nombre: '', rol: 'VENTAS', password: '', activo: true };
    }
    this.modalUsuario.set(true);
  }

  guardarUsuario(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    const id = this.usuarioEditId();
    const body: Record<string, unknown> = { usuario: this.usuarioForm.usuario, nombre: this.usuarioForm.nombre, rol: this.usuarioForm.rol };
    if (id) {
      body['activo'] = this.usuarioForm.activo;
      if (this.usuarioForm.password) body['password'] = this.usuarioForm.password;
    } else {
      body['password'] = this.usuarioForm.password;
    }
    const peticion = id ? this.erp.put<Fila>(`/api/usuarios/${id}`, body) : this.erp.post<Fila>('/api/usuarios', body);
    peticion.subscribe({
      next: (u) => {
        this.guardando.set(false);
        this.modalUsuario.set(false);
        this.mostrar(`Usuario ${u['usuario']} guardado.`);
        this.cargar();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }

  abrirParametro(p: Fila): void {
    this.parametroValor = String(p['valor'] ?? '');
    this.parametroEdit.set(p);
  }

  guardarParametro(clave: string): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.put<Fila>(`/api/parametros/${clave}`, { valor: this.parametroValor }).subscribe({
      next: (p) => {
        this.guardando.set(false);
        this.parametroEdit.set(null);
        this.mostrar(`Parámetro ${p['clave']} actualizado.`);
        this.cargar();
      },
      error: (error) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(error), true); },
    });
  }
}
