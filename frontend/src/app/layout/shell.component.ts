import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ErpService } from '../core/erp.service';

interface ItemMenu {
  ruta: string;
  etiqueta: string;
  icono: string;
  roles: string[];
}

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <div class="shell">
      <aside class="sidebar" [class.sidebar-abierta]="menuAbierto()">
        <div class="marca">
          <span class="logo-caja"><img src="favicon.svg" alt="" width="26" height="26" /></span>
          <div>
            <strong>Vulpex ERP</strong>
            <span>Gestión integral</span>
          </div>
        </div>

        <nav class="nav" aria-label="Módulos">
          <p class="nav-seccion">Operación</p>
          @for (item of menuVisible(); track item.ruta) {
            <a class="nav-item" [routerLink]="item.ruta" routerLinkActive="activo" (click)="menuAbierto.set(false)">
              <span class="nav-icono" aria-hidden="true">{{ item.icono }}</span>
              {{ item.etiqueta }}
            </a>
          }
        </nav>

        <div class="sidebar-pie">
          <div class="usuario-caja">
            <span class="avatar">{{ iniciales() }}</span>
            <div class="usuario-info">
              <strong>{{ usuario()?.nombre }}</strong>
              <span>{{ usuario()?.rol }}</span>
            </div>
          </div>
          <button class="btn btn-secundario btn-bloque" type="button" (click)="salir()">Cerrar sesión</button>
        </div>
      </aside>

      <div class="contenido">
        <header class="topbar">
          <button class="btn btn-secundario btn-sm btn-menu" type="button" (click)="menuAbierto.set(!menuAbierto())">☰ Menú</button>
          <div class="topbar-info">
            <span class="punto-verde"></span>
            <span>Entorno demo · datos ficticios</span>
          </div>
          <div class="topbar-usuario">
            @if (esAdmin()) {
              <button class="btn btn-secundario btn-sm" type="button" [disabled]="reiniciando()" (click)="reiniciarDemo()">
                {{ reiniciando() ? 'Reiniciando.' : 'Reiniciar demo' }}
              </button>
            }
            <span>{{ usuario()?.usuario }}</span>
            <span class="badge azul">{{ usuario()?.rol }}</span>
          </div>
        </header>
        <main class="pagina">
          <router-outlet />
        </main>
      </div>
    </div>
  `,
})
export class ShellComponent {
  private readonly erp = inject(ErpService);
  readonly usuario = this.erp.usuario;
  readonly menuAbierto = signal(false);
  readonly reiniciando = signal(false);
  readonly esAdmin = computed(() => this.erp.usuario()?.rol === 'ADMINISTRADOR');

  private readonly menu: ItemMenu[] = [
    { ruta: '/dashboard', etiqueta: 'Dashboard', icono: '◈', roles: [] },
    { ruta: '/comercial', etiqueta: 'Comercial', icono: '▤', roles: ['VENTAS', 'GERENCIA', 'ALMACEN'] },
    { ruta: '/logistica', etiqueta: 'Logística y compras', icono: '⇄', roles: ['LOGISTICA', 'GERENCIA', 'ALMACEN'] },
    { ruta: '/almacen', etiqueta: 'Almacén e inventario', icono: '▦', roles: ['ALMACEN', 'LOGISTICA', 'GERENCIA'] },
    { ruta: '/facturacion', etiqueta: 'Facturación', icono: '▣', roles: ['VENTAS', 'GERENCIA'] },
    { ruta: '/finanzas', etiqueta: 'Finanzas y cobranzas', icono: '$', roles: ['VENTAS', 'LOGISTICA', 'GERENCIA'] },
    { ruta: '/transporte', etiqueta: 'Flota y mantenimiento', icono: '⛭', roles: ['OPERACIONES', 'GERENCIA'] },
    { ruta: '/rrhh', etiqueta: 'RRHH y planilla', icono: '◉', roles: ['RRHH', 'GERENCIA'] },
    { ruta: '/manufactura', etiqueta: 'Manufactura y calidad', icono: '⚒', roles: ['OPERACIONES', 'GERENCIA'] },
    { ruta: '/tareas', etiqueta: 'Tareas', icono: '✓', roles: [] },
    { ruta: '/reportes', etiqueta: 'Reportes', icono: '▥', roles: [] },
    { ruta: '/admin', etiqueta: 'Administración', icono: '⚙', roles: ['ADMINISTRADOR'] },
  ];

  readonly menuVisible = computed(() => this.menu.filter((item) => item.roles.length === 0 || this.erp.puede(...item.roles)));
  readonly iniciales = computed(() => {
    const nombre = this.usuario()?.nombre ?? 'N';
    return nombre.split(' ').slice(0, 2).map((p) => p[0]).join('').toUpperCase();
  });

  salir(): void {
    this.erp.logout();
  }

  reiniciarDemo(): void {
    if (this.reiniciando()) return;
    if (!window.confirm('¿Restablecer todos los datos de demostración? Se perderán los cambios locales.')) return;
    this.reiniciando.set(true);
    this.erp.post('/api/demo/reiniciar').subscribe({
      next: () => window.location.reload(),
      error: (error) => {
        this.reiniciando.set(false);
        window.alert(this.erp.mensajeError(error, 'No se pudieron restablecer los datos.'));
      },
    });
  }
}
