export type Fila = Record<string, any>;

export interface Usuario {
  id: number;
  usuario: string;
  nombre: string;
  rol: string;
}

export interface Sesion {
  token: string;
  usuario: Usuario;
}

export interface DashboardData {
  kpis: Record<string, number>;
  ventasPorMes: { mes: string; total: number }[];
  stockCritico: Fila[];
  ultimosMovimientos: Fila[];
  alertas: Fila[];
}

export interface ReportesData {
  valorizacion: Fila[];
  ventasPorCliente: Fila[];
  asistencia: Fila[];
  produccion: Fila[];
}
