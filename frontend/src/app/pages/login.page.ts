import { Component, OnInit, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { ErpService } from '../core/erp.service';

@Component({
  selector: 'app-login',
  imports: [],
  template: `
    <div class="login-fondo">
      <div class="login-panel">
        <div class="login-marca">
          <span class="logo-caja logo-grande"><img src="favicon.svg" alt="" width="32" height="32" /></span>
          <div>
            <h1>Vulpex ERP</h1>
            <p>Gestión comercial, logística, almacén, operaciones y finanzas</p>
          </div>
        </div>

        <form class="login-form" (submit)="entrar($event)">
          <label class="campo">
            <span>Usuario</span>
            <input type="text" autocomplete="username" placeholder="admin" [value]="usuario()" (input)="usuario.set($any($event.target).value)" />
          </label>
          <label class="campo">
            <span>Contraseña</span>
            <input type="password" autocomplete="current-password" placeholder="••••••" [value]="password()" (input)="password.set($any($event.target).value)" />
          </label>
          @if (error(); as mensaje) {
            <div class="aviso aviso-error">{{ mensaje }}</div>
          }
          <button class="btn btn-primario btn-bloque" type="submit" [disabled]="cargando()">
            {{ cargando() ? 'Ingresando…' : 'Ingresar' }}
          </button>
        </form>

        <div class="login-demo">
          <p>Cuentas de demostración</p>
          <div class="demo-grid">
            @for (cuenta of cuentasDemo; track cuenta.usuario) {
              <button type="button" class="demo-cuenta" (click)="usarCuenta(cuenta.usuario, cuenta.password)">
                <strong>{{ cuenta.rol }}</strong>
                <span>{{ cuenta.usuario }} / {{ cuenta.password }}</span>
              </button>
            }
          </div>
        </div>
      </div>
    </div>
  `,
})
export class LoginPage implements OnInit {
  private readonly erp = inject(ErpService);
  private readonly router = inject(Router);

  readonly usuario = signal('admin');
  readonly password = signal('admin123');
  readonly error = signal<string | null>(null);
  readonly cargando = signal(false);

  readonly cuentasDemo = [
    { rol: 'Administrador', usuario: 'admin', password: 'admin123' },
    { rol: 'Ventas', usuario: 'ventas', password: 'ventas123' },
    { rol: 'Almacén', usuario: 'almacen', password: 'almacen123' },
    { rol: 'Logística', usuario: 'logistica', password: 'logistica123' },
    { rol: 'Gerencia', usuario: 'gerencia', password: 'gerencia123' },
    { rol: 'RRHH', usuario: 'rrhh', password: 'rrhh123' },
    { rol: 'Operaciones', usuario: 'operaciones', password: 'operaciones123' },
  ];

  ngOnInit(): void {
    if (this.erp.usuario()) void this.router.navigate(['/dashboard']);
  }

  usarCuenta(usuario: string, password: string): void {
    this.usuario.set(usuario);
    this.password.set(password);
    this.error.set(null);
    this.entrar();
  }

  entrar(evento?: Event): void {
    evento?.preventDefault();
    if (this.cargando()) return;
    this.error.set(null);
    this.cargando.set(true);
    this.erp.login(this.usuario().trim(), this.password()).subscribe({
      next: () => {
        this.cargando.set(false);
        void this.router.navigate(['/dashboard']);
      },
      error: (error) => {
        this.cargando.set(false);
        this.error.set(error?.error?.mensaje || 'No se pudo iniciar sesión.');
      },
    });
  }
}
