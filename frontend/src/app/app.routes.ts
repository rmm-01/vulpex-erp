import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';
import { roleGuard } from './core/role.guard';
import { ShellComponent } from './layout/shell.component';
import { LoginPage } from './pages/login.page';
import { DashboardPage } from './pages/dashboard.page';
import { ComercialPage } from './pages/comercial.page';
import { LogisticaPage } from './pages/logistica.page';
import { AlmacenPage } from './pages/almacen.page';
import { FacturacionPage } from './pages/facturacion.page';
import { TransportePage } from './pages/transporte.page';
import { RrhhPage } from './pages/rrhh.page';
import { ProduccionPage } from './pages/produccion.page';
import { LaboratorioPage } from './pages/laboratorio.page';
import { TareasPage } from './pages/tareas.page';
import { ReportesPage } from './pages/reportes.page';
import { AdminPage } from './pages/admin.page';
import { FinanzasPage } from './pages/finanzas.page';

export const routes: Routes = [
  { path: 'login', component: LoginPage },
  {
    path: '',
    component: ShellComponent,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', component: DashboardPage },
      { path: 'comercial', component: ComercialPage, canActivate: [roleGuard], data: { roles: ['VENTAS', 'GERENCIA', 'ALMACEN'] } },
      { path: 'logistica', component: LogisticaPage, canActivate: [roleGuard], data: { roles: ['LOGISTICA', 'GERENCIA', 'ALMACEN'] } },
      { path: 'almacen', component: AlmacenPage, canActivate: [roleGuard], data: { roles: ['ALMACEN', 'LOGISTICA', 'GERENCIA'] } },
      { path: 'facturacion', component: FacturacionPage, canActivate: [roleGuard], data: { roles: ['VENTAS', 'GERENCIA'] } },
      { path: 'finanzas', component: FinanzasPage, canActivate: [roleGuard], data: { roles: ['VENTAS', 'LOGISTICA', 'GERENCIA'] } },
      { path: 'transporte', component: TransportePage, canActivate: [roleGuard], data: { roles: ['OPERACIONES', 'GERENCIA'] } },
      { path: 'rrhh', component: RrhhPage, canActivate: [roleGuard], data: { roles: ['RRHH', 'GERENCIA'] } },
      { path: 'produccion', component: ProduccionPage, canActivate: [roleGuard], data: { roles: ['OPERACIONES', 'GERENCIA'] } },
      { path: 'laboratorio', component: LaboratorioPage, canActivate: [roleGuard], data: { roles: ['OPERACIONES', 'GERENCIA'] } },
      { path: 'tareas', component: TareasPage },
      { path: 'reportes', component: ReportesPage },
      { path: 'admin', component: AdminPage, canActivate: [roleGuard], data: { roles: ['ADMINISTRADOR'] } },
      { path: '**', redirectTo: 'dashboard' },
    ],
  },
];
