import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';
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

export const routes: Routes = [
  { path: 'login', component: LoginPage },
  {
    path: '',
    component: ShellComponent,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', component: DashboardPage },
      { path: 'comercial', component: ComercialPage },
      { path: 'logistica', component: LogisticaPage },
      { path: 'almacen', component: AlmacenPage },
      { path: 'facturacion', component: FacturacionPage },
      { path: 'transporte', component: TransportePage },
      { path: 'rrhh', component: RrhhPage },
      { path: 'produccion', component: ProduccionPage },
      { path: 'laboratorio', component: LaboratorioPage },
      { path: 'tareas', component: TareasPage },
      { path: 'reportes', component: ReportesPage },
      { path: 'admin', component: AdminPage },
      { path: '**', redirectTo: 'dashboard' },
    ],
  },
];
